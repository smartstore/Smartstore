using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Autofac;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;
using Moq;
using NUnit.Framework;
using Smartstore.Caching;
using Smartstore.Core.Bootstrapping;
using Smartstore.Core.Common.Services;
using Smartstore.Core.Data;
using Smartstore.Core.Identity;
using Smartstore.Core.Security;
using Smartstore.Core.Stores;
using Smartstore.Engine;
using Smartstore.Events;
using Smartstore.Net;
using PasswordHasher = Smartstore.Core.Identity.PasswordHasher;

namespace Smartstore.Core.Tests.Identity;

/// <summary>
/// Runs sign-ins through the real cookie authentication handler, as configured by <see cref="IdentityStarter"/>.
/// </summary>
[TestFixture]
public class SecurityStampTests : ServiceTestBase
{
    private IContainer _appServices;
    private ServiceProvider _services;
    private GenericAttributeService _genericAttributeService;

    [OneTimeSetUp]
    public new void SetUp()
    {
        var customerSettings = new CustomerSettings();

        var containerBuilder = new ContainerBuilder();
        containerBuilder.RegisterInstance(customerSettings);
        containerBuilder.RegisterType<HttpContextAccessor>().As<IHttpContextAccessor>();
        _appServices = containerBuilder.Build();

        var appContext = new Mock<IApplicationContext>();
        appContext.Setup(x => x.IsInstalled).Returns(true);
        appContext.Setup(x => x.Services).Returns(_appServices);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(appContext.Object);
        services.AddSingleton(customerSettings);
        new IdentityStarter().ConfigureServices(services, appContext.Object);

        // Registered by Autofac in production.
        services.AddScoped(_ => new Lazy<SmartDbContext>(() => DbContext));
        services.AddScoped<IUserStore<Customer>>(_ => new UserStore(
            DbContext,
            new Lazy<IGdprTool>(() => Mock.Of<IGdprTool>()),
            NullRequestCache.Instance,
            customerSettings,
            new IdentityErrorDescriber()));
        services.AddScoped(_ => Mock.Of<IRoleStore<CustomerRole>>());
        services.AddScoped<ILookupNormalizer, VoidLookupNormalizer>();
        services.AddScoped<IPasswordHasher<Customer>>(_ =>
            new PasswordHasher(new Encryptor(new SecuritySettings()), customerSettings));

        _services = services.BuildServiceProvider();

        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(x => x.CurrentStore).Returns(new Store { Id = 1 });
        _genericAttributeService = new GenericAttributeService(DbContext, storeContext.Object, Mock.Of<IEventPublisher>());

        if (!DbContext.CustomerRoles.Any(x => x.SystemName == SystemCustomerRoleNames.Registered))
        {
            DbContext.CustomerRoles.Add(new CustomerRole
            {
                Name = SystemCustomerRoleNames.Registered,
                SystemName = SystemCustomerRoleNames.Registered,
                Active = true
            });
            DbContext.SaveChanges();
        }
    }

    [OneTimeTearDown]
    public new void TearDown()
    {
        _services.Dispose();
        _appServices.Dispose();
    }

    [Test]
    public async Task Password_change_signs_out_all_other_sessions()
    {
        var customer = await CreateCustomerAsync();
        var chrome = await SignInAsync(customer);
        var firefox = await SignInAsync(customer);

        Assert.That(await IsSignedInAsync(chrome), Is.True);
        Assert.That(await IsSignedInAsync(firefox), Is.True);

        using (var request = await BeginRequestAsync(chrome))
        {
            await ChangePasswordAsync(request, customer);
            await request.SignInManager.RefreshCurrentSignInAsync(customer);
            chrome = request.IssuedCookie;
        }

        Assert.That(chrome, Is.Not.Null);
        Assert.That(await IsSignedInAsync(chrome), Is.True);
        Assert.That(await IsSignedInAsync(firefox), Is.False);

        // The second change updates the existing stamp.
        using (var request = await BeginRequestAsync())
        {
            await ChangePasswordAsync(request, customer);
        }

        Assert.That(await IsSignedInAsync(chrome), Is.False);
    }

    [Test]
    public async Task Cookie_without_stamp_stays_valid_until_password_changes()
    {
        var customer = await CreateCustomerAsync();
        Assert.That(customer.GenericAttributes.SecurityStamp, Is.Null);

        string cookie;
        using (var request = await BeginRequestAsync())
        {
            // Cookie issued before security stamps were introduced.
            var identity = new ClaimsIdentity(IdentityConstants.ApplicationScheme);
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, customer.Id.ToString()));
            await request.HttpContext.SignInAsync(IdentityConstants.ApplicationScheme, new ClaimsPrincipal(identity));
            cookie = request.IssuedCookie;
        }

        Assert.That(await IsSignedInAsync(cookie), Is.True);

        using (var request = await BeginRequestAsync())
        {
            await ChangePasswordAsync(request, customer);
        }

        Assert.That(await IsSignedInAsync(cookie), Is.False);

        var isPersisted = DbContext.GenericAttributes.AsNoTracking().Any(x =>
            x.EntityId == customer.Id && x.KeyGroup == nameof(Customer) && x.Key == SystemCustomerAttributeNames.SecurityStamp);
        Assert.That(isPersisted, Is.True);
    }

    [Test]
    public async Task Password_change_by_administrator_keeps_session_of_administrator()
    {
        var admin = await CreateCustomerAsync();
        var customer = await CreateCustomerAsync();
        var adminCookie = await SignInAsync(admin);
        var customerCookie = await SignInAsync(customer);

        using (var request = await BeginRequestAsync(adminCookie))
        {
            await ChangePasswordAsync(request, customer);
            await request.SignInManager.RefreshCurrentSignInAsync(customer);

            // The administrator must not be signed in as the customer.
            Assert.That(request.IssuedCookie, Is.Null);
        }

        Assert.That(await IsSignedInAsync(adminCookie), Is.True);
        Assert.That(await IsSignedInAsync(customerCookie), Is.False);
    }

    [Test]
    public async Task Password_reset_token_can_only_be_used_once()
    {
        var customer = await CreateCustomerAsync();

        using var request = await BeginRequestAsync();
        var token = await request.UserManager.GeneratePasswordResetTokenAsync(customer);

        var first = await request.UserManager.ResetPasswordAsync(customer, token, "First-Passw0rd!");
        var second = await request.UserManager.ResetPasswordAsync(customer, token, "Second-Passw0rd!");

        Assert.That(first.Succeeded, Is.True);
        Assert.That(second.Succeeded, Is.False);
    }

    #region Helpers

    private async Task<Customer> CreateCustomerAsync()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var customer = new Customer
        {
            Email = email,
            Username = email,
            PasswordFormat = PasswordFormat.Hashed,
            Active = true,
            CreatedOnUtc = DateTime.UtcNow,
            LastActivityDateUtc = DateTime.UtcNow
        };

        // The base class mocks IGenericAttributeService without filtering by entity. Use the real one,
        // which returns a read-only collection as long as the customer has not been saved.
        UseGenericAttributes(customer);

        using var request = await BeginRequestAsync();
        var result = await request.UserManager.CreateAsync(customer, "Initial-Passw0rd!");
        Assert.That(result.Succeeded, Is.True, result.ToString());

        UseGenericAttributes(customer);

        return customer;
    }

    private void UseGenericAttributes(Customer customer)
    {
        customer.SetGenericAttributes(_genericAttributeService.GetAttributesForEntity(nameof(Customer), customer.Id));
    }

    private static async Task ChangePasswordAsync(TestRequest request, Customer customer)
    {
        var token = await request.UserManager.GeneratePasswordResetTokenAsync(customer);
        var result = await request.UserManager.ResetPasswordAsync(customer, token, "Changed-Passw0rd!");
        Assert.That(result.Succeeded, Is.True, result.ToString());
    }

    private async Task<string> SignInAsync(Customer customer)
    {
        using var request = await BeginRequestAsync();
        await request.SignInManager.SignInAsync(customer, isPersistent: true);

        return request.IssuedCookie;
    }

    private async Task<bool> IsSignedInAsync(string cookie)
    {
        using var request = await BeginRequestAsync(cookie);
        return request.HttpContext.User.Identity?.IsAuthenticated == true;
    }

    private async Task<TestRequest> BeginRequestAsync(string cookie = null)
    {
        var request = new TestRequest(_services.CreateScope(), cookie);
        _services.GetRequiredService<IHttpContextAccessor>().HttpContext = request.HttpContext;

        // Same as the authentication middleware.
        var result = await request.HttpContext.AuthenticateAsync();
        if (result.Principal != null)
        {
            request.HttpContext.User = result.Principal;
        }

        return request;
    }

    private sealed class TestRequest : IDisposable
    {
        private readonly IServiceScope _scope;

        public TestRequest(IServiceScope scope, string cookie)
        {
            _scope = scope;

            HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            HttpContext.Request.Scheme = "https";
            HttpContext.Request.Host = new HostString("localhost");
            HttpContext.Request.Headers.Cookie = cookie;
        }

        public DefaultHttpContext HttpContext { get; }

        public UserManager<Customer> UserManager
            => _scope.ServiceProvider.GetRequiredService<UserManager<Customer>>();

        public SignInManager<Customer> SignInManager
        {
            get
            {
                var signInManager = _scope.ServiceProvider.GetRequiredService<SignInManager<Customer>>();
                signInManager.Context = HttpContext;
                return signInManager;
            }
        }

        /// <summary>
        /// The authentication cookie sent to the browser, or <c>null</c> if none was issued.
        /// </summary>
        public string IssuedCookie
            => SetCookieHeaderValue.ParseList(HttpContext.Response.Headers.SetCookie.ToList())
                .Where(x => x.Name == CookieNames.Identity && x.Value.Length > 0)
                .Select(x => $"{x.Name}={x.Value}")
                .LastOrDefault();

        public void Dispose()
            => _scope.Dispose();
    }

    #endregion
}
