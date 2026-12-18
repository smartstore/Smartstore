using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Smartstore.Core.Identity;

/// <summary>
/// Rejects authentication cookies with an outdated security stamp on the very next request,
/// instead of waiting for <see cref="SecurityStampValidatorOptions.ValidationInterval"/> to elapse.
/// </summary>
public class SmartSecurityStampValidator : SecurityStampValidator<Customer>
{
    public SmartSecurityStampValidator(
        IOptions<SecurityStampValidatorOptions> options,
        SignInManager<Customer> signInManager,
        ILoggerFactory loggerFactory)
        : base(options, signInManager, loggerFactory)
    {
    }

    /// <inheritdoc />
    public override async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        // INFO: A ValidationInterval of zero would also rebuild the principal and renew the cookie on every request.
        // Checking the stamp only is cheap: the customer is tracked afterwards and reused by the work context.
        if (await VerifySecurityStamp(context.Principal) == null)
        {
            context.RejectPrincipal();
            await SignInManager.SignOutAsync();
            await SignInManager.Context.SignOutAsync(IdentityConstants.TwoFactorRememberMeScheme);

            return;
        }

        // Periodically refreshes the principal.
        await base.ValidateAsync(context);
    }
}
