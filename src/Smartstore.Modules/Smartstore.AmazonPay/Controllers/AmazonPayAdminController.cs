using System.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Smartstore.AmazonPay.Services;
using Smartstore.ComponentModel;
using Smartstore.Core.Common.Configuration;
using Smartstore.Core.Content.Menus;
using Smartstore.Core.Data;
using Smartstore.Core.Security;
using Smartstore.Core.Stores;
using Smartstore.Engine.Modularity;
using Smartstore.Http;
using Smartstore.Web.Controllers;
using Smartstore.Web.Modelling.Settings;

namespace Smartstore.AmazonPay.Controllers;

[Route("[area]/amazonpay/{action=index}/{id?}")]
public class AmazonPayAdminController : AdminController
{
    private readonly SmartDbContext _db;
    private readonly IAmazonPayService _amazonPayService;
    private readonly IProviderManager _providerManager;
    private readonly CompanyInformationSettings _companyInformationSettings;

    public AmazonPayAdminController(
        SmartDbContext db,
        IAmazonPayService amazonPayService,
        IProviderManager providerManager,
        CompanyInformationSettings companyInformationSettings)
    {
        _db = db;
        _amazonPayService = amazonPayService;
        _providerManager = providerManager;
        _companyInformationSettings = companyInformationSettings;
    }

    [LoadSetting]
    [Permission(Permissions.Configuration.PaymentMethod.Read)]
    public async Task<IActionResult> Configure(AmazonPaySettings settings)
    {
        var language = Services.WorkContext.WorkingLanguage;
        var store = Services.StoreContext.CurrentStore;
        var allStores = Services.StoreContext.GetAllStores();
        var module = Services.ApplicationContext.ModuleCatalog.GetModuleByName("Smartstore.AmazonPay");

        var model = MiniMapper.Map<AmazonPaySettings, ConfigurationModel>(settings);
        model.ModuleVersion = module.Version.ToString();
        model.LeadCode = AmazonPayProvider.LeadCode;
        model.PlatformId = AmazonPayProvider.PlatformId;
        model.MerchantStoreDescription = store.Name.Truncate(2048);
        model.LanguageLocale = language.UniqueSeoCode.EmptyNull().ToLower() switch
        {
            "en" => "en_GB",
            "fr" => "fr_FR",
            "it" => "it_IT",
            "es" => "es_ES",
            _ => "de_DE",
        };

        if (_companyInformationSettings.CountryId != 0)
        {
            var merchantCountry = await _db.Countries.FindByIdAsync(_companyInformationSettings.CountryId, false);
            if (merchantCountry != null)
            {
                model.MerchantCountry = merchantCountry.GetLocalized(x => x.Name, language, false, false);
            }
        }

        // URLs. SSL required!
        // https://developer.amazon.com/de/docs/amazon-pay-checkout/get-set-up-for-integration.html#2-add-domains-to-seller-central
        try
        {
            foreach (var entity in allStores)
            {
                var baseUri = entity.GetBaseUri();
                var baseUrl = baseUri.ToString().EmptyNull().TrimEnd('/').NullEmpty();
                var checkoutReviewUrl = CreateUrl(nameof(AmazonPayController.CheckoutReview), baseUri);
                var signIn = CreateUrl(nameof(AmazonPayController.SignIn), baseUri);

                if (baseUrl != null)
                {
                    model.MerchantLoginDomains.Add(baseUrl);
                    if (entity.Id == store.Id)
                    {
                        model.CurrentMerchantLoginDomains.Add(baseUrl);
                    }
                }

                model.MerchantLoginRedirectUrls.Add(checkoutReviewUrl);
                model.MerchantLoginRedirectUrls.Add(signIn);

                if (entity.Id == store.Id)
                {
                    model.CurrentMerchantLoginRedirectUrls.Add(checkoutReviewUrl);
                    model.CurrentMerchantLoginRedirectUrls.Add(signIn);

                    model.IpnUrl = CreateUrl(nameof(AmazonPayController.IPNHandler), baseUri);
                    model.MerchantSandboxIpnUrl = model.IpnUrl;
                    model.MerchantProductionIpnUrl = model.IpnUrl;

                    var topicUrl = await Url.TopicAsync("PrivacyInfo");
                    if (topicUrl.HasValue())
                    {
                        model.MerchantPrivacyNoticeUrl = WebHelper.GetAbsoluteUrl(topicUrl, Request, true, baseUri.Scheme);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex);
        }

        // ViewBag.
        ViewBag.PrimaryStoreCurrencyCode = Services.CurrencyService.PrimaryCurrency.CurrencyCode;
        ViewBag.Provider = _providerManager.GetProvider(AmazonPayProvider.SystemName).Metadata;

        ViewBag.TransactionTypes = new List<SelectListItem>
        {
            new()
            {
                Text = T("Plugins.Payments.AmazonPay.TransactionType.AuthAndCapture"),
                Value = ((int)AmazonPayTransactionType.AuthorizeAndCapture).ToString(),
                Selected = model.TransactionType == AmazonPayTransactionType.AuthorizeAndCapture,
            },
            new()
            {
                Text = T("Plugins.Payments.AmazonPay.TransactionType.Auth"),
                Value = ((int)AmazonPayTransactionType.Authorize).ToString(),
                Selected = model.TransactionType == AmazonPayTransactionType.Authorize
            }
        };

        ViewBag.SaveEmailAndPhones = new List<SelectListItem>
        {
            new()
            {
                Text = T("Common.Unspecified"),
                Value = string.Empty
            },
            new()
            {
                Text = T("Plugins.Payments.AmazonPay.AmazonPaySaveDataType.OnlyIfEmpty"),
                Value = ((int)AmazonPaySaveDataType.OnlyIfEmpty).ToString(),
                Selected = model.SaveEmailAndPhone == AmazonPaySaveDataType.OnlyIfEmpty,
            },
            new()
            {
                Text = T("Plugins.Payments.AmazonPay.AmazonPaySaveDataType.Always"),
                Value = ((int)AmazonPaySaveDataType.Always).ToString(),
                Selected = model.SaveEmailAndPhone == AmazonPaySaveDataType.Always
            }
        };

        return View(model);

        string CreateUrl(string action, Uri uri)
        {
            return Url.Action(action, "AmazonPay", new { area = string.Empty }, uri.Scheme, uri.Authority).TrimEnd('/');
        }
    }

    [HttpPost, SaveSetting]
    [Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> Configure(ConfigurationModel model, AmazonPaySettings settings)
    {
        if (!ModelState.IsValid)
        {
            return await Configure(settings);
        }

        ModelState.Clear();

        model.ClientId = model.ClientId.TrimSafe();
        model.SellerId = model.SellerId.TrimSafe();

        MiniMapper.Map(model, settings);

        NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));

        return RedirectToAction(nameof(Configure));
    }

    [HttpPost]
    [Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> UpdateAccessKeys(string accessData)
    {
        try
        {
            var storeScope = GetActiveStoreScopeConfiguration();
            await _amazonPayService.UpdateAccessKeysAsync(accessData, storeScope);

            NotifySuccess(T("Plugins.Payments.AmazonPay.SaveAccessDataSucceeded"));
        }
        catch (Exception ex)
        {
            NotifyError(ex.Message);
        }

        return RedirectToAction(nameof(Configure));
    }

    [HttpPost]
    [Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> UploadPrivateKey()
    {
        if (!Request.Form.Files.Any())
        {
            throw new BadHttpRequestException(T("Common.NoFileUploaded"));
        }

        var storeScope = GetActiveStoreScopeConfiguration();
        var settings = await Services.SettingFactory.LoadSettingsAsync<AmazonPaySettings>(storeScope);

        using var sourceStream = Request.Form.Files[0].OpenReadStream();
        var privateKey = await sourceStream.AsStringAsync();

        settings.PrivateKey = privateKey.TrimSafe();
        await Services.Settings.ApplySettingAsync(settings, x => x.PrivateKey, storeScope);
        await Services.DbContext.SaveChangesAsync();

        NotifySuccess(T("Admin.Common.DataSuccessfullySaved"));

        return Json(new { success = true });
    }

    [HttpPost]
    [Permission(Permissions.Configuration.PaymentMethod.Update)]
    public async Task<IActionResult> RemovePrivateKey()
    {
        var storeScope = GetActiveStoreScopeConfiguration();
        var settings = await Services.SettingFactory.LoadSettingsAsync<AmazonPaySettings>(storeScope);

        await Services.Settings.RemoveSettingAsync(settings, x => x.PrivateKey, storeScope);
        await Services.DbContext.SaveChangesAsync();

        return RedirectToAction(nameof(Configure));
    }
}