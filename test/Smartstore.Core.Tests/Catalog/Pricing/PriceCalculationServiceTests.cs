using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Moq;
using NUnit.Framework;
using Smartstore.Caching;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Core.Catalog.Discounts;
using Smartstore.Core.Catalog.Pricing;
using Smartstore.Core.Catalog.Products;
using Smartstore.Core.Checkout.Cart;
using Smartstore.Core.Checkout.Tax;
using Smartstore.Core.Common;
using Smartstore.Core.Common.Configuration;
using Smartstore.Core.Common.Services;
using Smartstore.Core.Identity;
using Smartstore.Core.Localization;
using Smartstore.Core.Stores;
using Smartstore.Core.Tests.Catalog.Pricing.Calculators;
using Smartstore.Test.Common;

namespace Smartstore.Core.Tests.Catalog.Pricing;

// TODO: (mh) (core) Whatever you add to the DbContext here, you must remove it after test is done!

[TestFixture]
public class PriceCalculationServiceTests : ServiceTestBase
{
    PriceCalculationService _priceCalcService;

    IStoreContext _storeContext;
    IWorkContext _workContext;
    IPriceCalculatorFactory _priceCalculatorFactory;
    ITaxCalculator _taxCalculator;
    IProductAttributeMaterializer _productAttributeMaterializer;
    IProductService _productService;
    IDiscountService _discountService;

    ICurrencyService _currencyService;
    IRoundingHelper _roundingHelper;
    ITaxService _taxService;
    IRequestCache _requestCache;

    CurrencySettings _currencySettings;
    PriceSettings _priceSettings;
    TaxSettings _taxSettings;
    Store _store;
    Currency _currency;
    Customer _customer;
    Language _language;
    Product _product;
    ShoppingCartItem _sci;

    PriceCalculationContext _priceCalculationContext;
    ProductBatchContext _productBatchContext;

    [OneTimeSetUp]
    public new void SetUp()
    {
        _store = new Store { Id = 1 };
        _currency = new Currency { Id = 1 };
        _customer = new Customer { Id = 1 };
        _language = new Language { Id = 1 };

        _requestCache = new NullRequestCache();

        var storeContextMock = new Mock<IStoreContext>();
        _storeContext = storeContextMock.Object;
        storeContextMock.Setup(x => x.CurrentStore).Returns(_store);

        var workContextMock = new Mock<IWorkContext>();
        _workContext = workContextMock.Object;
        workContextMock.Setup(x => x.WorkingCurrency).Returns(_currency);
        workContextMock.Setup(x => x.WorkingLanguage).Returns(_language);

        _currencySettings = new CurrencySettings();
        _priceSettings = new PriceSettings();
        _taxSettings = new TaxSettings();

        var productServiceMock = new Mock<IProductService>();
        _productService = productServiceMock.Object;

        var productAttributeMaterializerMock = new Mock<IProductAttributeMaterializer>();
        _productAttributeMaterializer = productAttributeMaterializerMock.Object;

        var taxServiceMock = new Mock<ITaxService>();
        _taxService = taxServiceMock.Object;

        var discountServiceMock = new Mock<IDiscountService>();
        _discountService = discountServiceMock.Object;

        discountServiceMock
            .Setup(x => x.GetAllDiscountsAsync(DiscountType.AssignedToCategories, It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<Discount>());
        discountServiceMock
            .Setup(x => x.GetAllDiscountsAsync(DiscountType.AssignedToManufacturers, It.IsAny<string>(), It.IsAny<bool>()))
            .ReturnsAsync(new List<Discount>());

        discountServiceMock
            .Setup(x => x.IsDiscountValidAsync(It.IsAny<Discount>(), _customer, It.IsAny<string>(), It.IsAny<Store>(), It.IsAny<DiscountValidationFlags>()))
            .ReturnsAsync(true);

        var currencyServiceMock = new Mock<ICurrencyService>();
        _currencyService = currencyServiceMock.Object;
        currencyServiceMock.Setup(x => x.PrimaryCurrency).Returns(_currency);
        currencyServiceMock.Setup(x => x.PrimaryExchangeCurrency).Returns(_currency);

        _roundingHelper = new RoundingHelper(_workContext, _currencySettings);

        var priceLabelService = new Mock<IPriceLabelService>();

        // INFO: no mocking here to use real implementation.
        _taxCalculator = new TaxCalculator(DbContext, _workContext, _roundingHelper, _taxService, _taxSettings);

        // INFO: Create real instance of PriceCalculatorFactory with own instances of Calculators
        var calculators = new List<Lazy<IPriceCalculator, PriceCalculatorMetadata>>();
        _priceCalculatorFactory = new PriceCalculatorFactory(_requestCache, calculators);
        calculators.AddRange(base.GetPriceCalculators(_priceCalculatorFactory, _discountService, _priceSettings));

        _priceCalcService = new PriceCalculationService(
            DbContext,
            _workContext,
            _storeContext,
            _priceCalculatorFactory,
            _taxCalculator,
            _productService,
            _productAttributeMaterializer,
            _taxService,
            _currencyService,
            _roundingHelper,
            priceLabelService.Object,
            _priceSettings,
            _currencySettings,
            _taxSettings);
    }

    [SetUp]
    public async Task Reset()
    {
        _priceCalcService.T = NullLocalizer.Instance;
        _product = new Product
        {
            Id = 1,
            Name = "Product name 1",
            Price = 12.34M,
            CustomerEntersPrice = false,
            Published = true,
            ProductType = ProductType.SimpleProduct
        };

        _sci = new ShoppingCartItem
        {
            Customer = _customer,
            CustomerId = _customer.Id,
            Product = _product,
            ProductId = _product.Id,
            Quantity = 2,
        };

        _productBatchContext = new ProductBatchContext(new List<Product> { _product }, DbContext, LifetimeScope, _store, _customer, false);
        _priceCalculationContext = new PriceCalculationContext(_product, new PriceCalculationOptions(_productBatchContext, _customer, _store, _language, _currency)
        {
            IgnoreDiscounts = true
        })
        {
            Quantity = 1
        };

        DbContext.Discounts.RemoveRange(DbContext.Discounts);
        DbContext.Products.RemoveRange(DbContext.Products);
        await DbContext.SaveChangesAsync();
    }

    private void InitTierPrices()
    {
        _product.TierPrices.Add(new TierPrice
        {
            Id = 1,
            Price = 10,
            Quantity = 2,
            Product = _product,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        _product.TierPrices.Add(new TierPrice
        {
            Id = 2,
            Price = 8,
            Quantity = 5,
            Product = _product,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        _product.TierPrices.Add(new TierPrice
        {
            Id = 3,
            Price = 1,
            Quantity = 10,
            Product = _product,
            CalculationMethod = TierPriceCalculationMethod.Adjustment
        });

        _product.TierPrices.Add(new TierPrice
        {
            Id = 4,
            Price = 50,
            Quantity = 20,
            Product = _product,
            CalculationMethod = TierPriceCalculationMethod.Percental
        });

        // set HasTierPrices property
        _product.HasTierPrices = true;

        DbContext.Products.Add(_product);
    }

    private void InitTierPricesForCustomerRoles()
    {
        var customerRole1 = new CustomerRole
        {
            Id = 1,
            Name = "Some role 1",
            Active = true,
        };

        var customerRole2 = new CustomerRole
        {
            Id = 2,
            Name = "Some role 2",
            Active = true,
        };

        DbContext.CustomerRoles.Add(customerRole1);
        DbContext.CustomerRoles.Add(customerRole2);

        _product.TierPrices.Add(new TierPrice
        {
            Price = 10,
            Quantity = 2,
            Product = _product,
            CustomerRole = customerRole1,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        _product.TierPrices.Add(new TierPrice
        {
            Price = 9,
            Quantity = 2,
            Product = _product,
            CustomerRole = customerRole2,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        _product.TierPrices.Add(new TierPrice
        {
            Price = 8,
            Quantity = 5,
            Product = _product,
            CustomerRole = customerRole1,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        _product.TierPrices.Add(new TierPrice
        {
            Price = 5,
            Quantity = 10,
            Product = _product,
            CustomerRole = customerRole2,
            CalculationMethod = TierPriceCalculationMethod.Fixed
        });

        // set HasTierPrices property
        _product.HasTierPrices = true;

        DbContext.Products.Add(_product);
        DbContext.Customers.Add(_customer);

        _customer.CustomerRoleMappings.Add(new CustomerRoleMapping
        {
            CustomerId = _customer.Id,
            CustomerRoleId = customerRole1.Id,
            CustomerRole = customerRole1
        });
    }

    [TestCase("{0} / {1} {2}", "{0} / 100 g")]
    [TestCase("{1} {2} costs {0}", "100 g costs {0}")]
    [TestCase("{2} / {3} {1}", "{0} / 100 g")]
    [TestCase(null, "{0} / 100 g")]
    public void Can_format_base_price_without_package_content(string resource, string expected)
    {
        _priceCalcService.T = (key, _) =>
        {
            Assert.That(key, Is.EqualTo("Products.BasePriceInfo.LanguageInsensitive"));
            return resource == null ? new LocalizedString(key, true) : new LocalizedString(resource);
        };

        _product.BasePriceEnabled = true;
        _product.BasePriceAmount = 250;
        _product.BasePriceBaseAmount = 100;
        _product.BasePriceMeasureUnit = "g";
        var price = new Money(5m, _currency);

        var result = _priceCalcService.GetBasePriceInfo(_product, price, includePackageContentPerUnit: false, displayTaxSuffix: false);

        Assert.That(result, Is.EqualTo(string.Format(expected, new Money(2m, _currency))));
    }

    [Test]
    public async Task Store_local_price_remains_fixed_when_exchange_rates_change()
    {
        var store = new Store { Id = 159600, Name = "Hungary", Url = "https://test-hu.example/", DefaultCurrencyId = 159601 };
        var currency = new Currency
        {
            Id = 159601,
            Name = "Hungarian forint",
            CurrencyCode = "HUF",
            Rate = 400m,
            Published = true,
            RoundNumDecimals = 0
        };
        _product.Price = 34.90m;

        DbContext.Stores.Add(store);
        DbContext.Currencies.Add(currency);
        DbContext.Products.Add(_product);
        DbContext.ProductStorePrices.Add(new ProductStorePrice
        {
            ProductId = _product.Id,
            StoreId = store.Id,
            CurrencyId = currency.Id,
            Price = 12990m
        });

        try
        {
            await DbContext.SaveChangesAsync();

            async Task<decimal> CalculateAsync(Store currentStore)
            {
                var batch = new ProductBatchContext([_product], DbContext, LifetimeScope, currentStore, _customer, false);
                var options = new PriceCalculationOptions(batch, _customer, currentStore, _language, currency)
                {
                    IgnoreDiscounts = true
                };
                var result = await _priceCalcService.CalculatePriceAsync(new PriceCalculationContext(_product, options));
                return result.FinalPrice.Amount;
            }

            Assert.That(await CalculateAsync(store), Is.EqualTo(12990m));

            currency.Rate = 500m;
            await DbContext.SaveChangesAsync();

            Assert.That(await CalculateAsync(store), Is.EqualTo(12990m),
                "Changing the exchange rate must not alter the configured local selling price.");

            currency.Rate = 379.81m;
            await DbContext.SaveChangesAsync();
            Assert.That(await CalculateAsync(store), Is.EqualTo(12990m),
                "Non-integer exchange rates must not introduce rounding drift in native store prices.");

            currency.Rate = 500m;
            await DbContext.SaveChangesAsync();

            var otherStore = new Store { Id = 159602, Name = "Other", Url = "https://test-other.example/" };
            Assert.That(await CalculateAsync(otherStore), Is.EqualTo(34.90m * 500m),
                "Stores without an override must continue using the primary product price.");
        }
        finally
        {
            DbContext.ProductStorePrices.RemoveRange(DbContext.ProductStorePrices.Where(x => x.ProductId == _product.Id));
            DbContext.Products.Remove(_product);
            DbContext.Stores.Remove(store);
            DbContext.Currencies.Remove(currency);
            await DbContext.SaveChangesAsync();
        }
    }

    [Test]
    public async Task Store_local_prices_do_not_leak_across_stores()
    {
        var storeA = new Store { Id = 159610, Name = "Hungary", Url = "https://hu.example/", DefaultCurrencyId = 159611 };
        var storeB = new Store { Id = 159612, Name = "Czechia", Url = "https://cz.example/", DefaultCurrencyId = 159613 };
        var huf = new Currency { Id = 159611, Name = "Forint", CurrencyCode = "HUF", Rate = 400m, Published = true };
        var czk = new Currency { Id = 159613, Name = "Koruna", CurrencyCode = "CZK", Rate = 25m, Published = true };
        _product.Price = 34.90m;
        DbContext.Stores.AddRange(storeA, storeB);
        DbContext.Currencies.AddRange(huf, czk);
        DbContext.Products.Add(_product);
        DbContext.ProductStorePrices.AddRange(
            new ProductStorePrice { ProductId = _product.Id, StoreId = storeA.Id, CurrencyId = huf.Id, Price = 12990m },
            new ProductStorePrice { ProductId = _product.Id, StoreId = storeB.Id, CurrencyId = czk.Id, Price = 849m });

        try
        {
            await DbContext.SaveChangesAsync();

            async Task<decimal> PriceFor(Store store, Currency currency)
            {
                var batch = new ProductBatchContext([_product], DbContext, LifetimeScope, store, _customer, false);
                var options = new PriceCalculationOptions(batch, _customer, store, _language, currency)
                {
                    IgnoreDiscounts = true
                };
                var price = await _priceCalcService.CalculatePriceAsync(new PriceCalculationContext(_product, options));
                return price.FinalPrice.Amount;
            }

            Assert.That(await PriceFor(storeA, huf), Is.EqualTo(12990m));
            Assert.That(await PriceFor(storeB, czk), Is.EqualTo(849m));

            // An old HUF price must never be reinterpreted as CZK after changing the store currency.
            storeA.DefaultCurrencyId = czk.Id;
            Assert.That(await PriceFor(storeA, czk), Is.EqualTo(34.90m * 25m));
        }
        finally
        {
            DbContext.ProductStorePrices.RemoveRange(DbContext.ProductStorePrices.Where(x => x.ProductId == _product.Id));
            DbContext.Products.Remove(_product);
            DbContext.Stores.RemoveRange(storeA, storeB);
            DbContext.Currencies.RemoveRange(huf, czk);
            await DbContext.SaveChangesAsync();
        }
    }

    [Test]
    public async Task Store_local_price_is_applied_to_bundle_parts()
    {
        var store = new Store { Id = 159620, Name = "Bundle store", Url = "https://bundle.example/", DefaultCurrencyId = 159621 };
        var currency = new Currency { Id = 159621, Name = "Bundle currency", CurrencyCode = "HUF", Rate = 5m, Published = true };
        var part = new Product { Id = 159622, Name = "Part", Price = 2m, Published = true, ProductType = ProductType.SimpleProduct };
        var bundle = new Product
        {
            Id = 159623,
            Name = "Bundle",
            Price = 4m,
            Published = true,
            ProductType = ProductType.BundledProduct,
            BundlePerItemPricing = true
        };
        DbContext.Stores.Add(store);
        DbContext.Currencies.Add(currency);
        DbContext.Products.AddRange(part, bundle);
        DbContext.ProductStorePrices.Add(new ProductStorePrice
        {
            ProductId = part.Id,
            StoreId = store.Id,
            CurrencyId = currency.Id,
            Price = 10m
        });

        try
        {
            await DbContext.SaveChangesAsync();

            var parentBatch = new ProductBatchContext([bundle], DbContext, LifetimeScope, store, _customer, false);
            var childBatch = new ProductBatchContext([part], DbContext, LifetimeScope, store, _customer, false);
            var options = new PriceCalculationOptions(parentBatch, _customer, store, _language, currency)
            {
                ChildProductsBatchContext = childBatch,
                IgnoreDiscounts = true
            };
            var context = new PriceCalculationContext(bundle, options)
            {
                BundleItems = [new ProductBundleItem { Product = part, BundleProduct = bundle, Quantity = 2 }]
            };

            var price = await _priceCalcService.CalculatePriceAsync(context);
            Assert.That(price.FinalPrice.Amount, Is.EqualTo(20m));
        }
        finally
        {
            DbContext.ProductStorePrices.RemoveRange(DbContext.ProductStorePrices.Where(x => x.ProductId == part.Id));
            DbContext.Products.RemoveRange(part, bundle);
            DbContext.Stores.Remove(store);
            DbContext.Currencies.Remove(currency);
            await DbContext.SaveChangesAsync();
        }
    }

    [Test]
    public async Task Can_get_final_product_price()
    {
        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(12.34M);

        _priceCalculationContext.Quantity = 2;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        price.FinalPrice.Amount.ShouldEqual(12.34M);
    }

    [Test]
    public async Task Can_get_regular_bundle_price_from_item_prices()
    {
        var oliveOil = new Product
        {
            Id = 2,
            Price = 12.90M,
            Published = true,
            ProductType = ProductType.SimpleProduct
        };
        var herbMix = new Product
        {
            Id = 3,
            Price = 4.90M,
            Published = true,
            ProductType = ProductType.SimpleProduct
        };

        _product.ProductType = ProductType.BundledProduct;
        _product.BundlePerItemPricing = true;
        _product.Price = 17.03M;

        _priceCalculationContext.BundleItems =
        [
            new ProductBundleItem
            {
                Product = oliveOil,
                BundleProduct = _product,
                Quantity = 1,
                Discount = 25,
                DiscountPercentage = true
            },
            new ProductBundleItem
            {
                Product = herbMix,
                BundleProduct = _product,
                Quantity = 2,
                Discount = 25,
                DiscountPercentage = true
            }
        ];

        _priceCalculationContext.Options.ChildProductsBatchContext = new ProductBatchContext(
            [oliveOil, herbMix],
            DbContext,
            LifetimeScope,
            _store,
            _customer,
            false);
        _priceCalculationContext.Options.IgnoreDiscounts = false;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(price.FinalPrice.Amount, Is.EqualTo(17.025M));
            Assert.That(price.RegularPrice?.Amount, Is.EqualTo(22.70M));
            Assert.That(price.Saving.SavingPercent, Is.EqualTo(25));
        }
    }

    [TestCase(null, 0, 20, 20, 100)]
    [TestCase(true, 15, 20, 17, 85)]
    [TestCase(false, 10, 20, 20, 90)]
    [TestCase(null, 0, -2, -2, 100)]
    public async Task Can_get_attribute_price_adjustment(
        bool? usePercentage,
        decimal discountValue,
        decimal adjustment,
        decimal expectedAdjustment,
        decimal expectedPrice)
    {
        _product.Price = 100m;

        var attribute = new ProductVariantAttribute
        {
            Product = _product,
            ProductAttribute = new ProductAttribute { Name = "Attribute" }
        };
        var attributeValue = new ProductVariantAttributeValue
        {
            ProductVariantAttribute = attribute,
            Name = "Value",
            PriceAdjustment = adjustment
        };
        attribute.ProductVariantAttributeValues.Add(attributeValue);
        _product.ProductVariantAttributes.Add(attribute);

        if (usePercentage.HasValue)
        {
            var discount = new Discount
            {
                Id = 1,
                Name = "Discount",
                DiscountType = DiscountType.AssignedToSkus,
                UsePercentage = usePercentage.Value,
                DiscountPercentage = usePercentage.Value ? discountValue : 0m,
                DiscountAmount = usePercentage.Value ? 0m : discountValue,
                DiscountLimitation = DiscountLimitationType.Unlimited
            };

            discount.AppliedToProducts.Add(_product);
            _product.AppliedDiscounts.Add(discount);
            _product.HasDiscountsApplied = true;
            DbContext.Discounts.Add(discount);
        }

        DbContext.Products.Add(_product);
        await DbContext.SaveChangesAsync();

        _priceCalculationContext.Options.DeterminePriceAdjustments = true;
        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.DiscountValidationFlags = DiscountValidationFlags.None;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        using (Assert.EnterMultipleScope())
        {
            price.AttributePriceAdjustments.Single().Price.Amount.ShouldEqual(expectedAdjustment);
            price.FinalPrice.Amount.ShouldEqual(expectedPrice);
        }
    }

    [Test]
    public async Task Can_get_final_product_price_with_tier_prices()
    {
        InitTierPrices();

        await DbContext.SaveChangesAsync();

        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.IgnoreTierPrices = false;

        _priceCalculationContext.Quantity = 1;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(12.34M);

        _priceCalculationContext.Quantity = 2;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10);

        _priceCalculationContext.Quantity = 3;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10);

        _priceCalculationContext.Quantity = 5;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(8);

        _priceCalculationContext.Quantity = 10;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(11.34M);

        _priceCalculationContext.Quantity = 20;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(6.17M);
    }

    [Test]
    public async Task Can_get_final_product_price_with_tier_prices_by_customer_role()
    {
        InitTierPricesForCustomerRoles();

        await DbContext.SaveChangesAsync();

        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.IgnoreTierPrices = false;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(12.34M);

        _priceCalculationContext.Quantity = 2;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10);

        _priceCalculationContext.Quantity = 3;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10);

        _priceCalculationContext.Quantity = 5;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(8);

        _priceCalculationContext.Quantity = 10;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(8);
    }

    [Test]
    public async Task Can_apply_percentage_discount_on_tier_price()
    {
        InitTierPrices();

        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.IgnoreTierPrices = false;
        _priceCalculationContext.Options.DiscountValidationFlags = DiscountValidationFlags.None;
        _priceCalculationContext.Options.IgnorePercentageDiscountOnTierPrices = false;
        _priceCalculationContext.Quantity = 5;

        var discount = new Discount
        {
            Id = 1,
            Name = "Discount 1",
            DiscountType = DiscountType.AssignedToSkus,
            UsePercentage = true,
            DiscountPercentage = 10,
            DiscountLimitation = DiscountLimitationType.Unlimited
        };

        discount.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount);
        _product.HasDiscountsApplied = true;

        DbContext.Discounts.Add(discount);
        DbContext.Products.Add(_product);

        await DbContext.SaveChangesAsync();

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        // 8.00 (tier price) - 0.80 (10% discount on tier price).
        price.FinalPrice.Amount.ShouldEqual(7.20);
    }

    [Test]
    public async Task Can_get_final_product_price_with_custom_additional_charge()
    {
        _priceCalculationContext.Metadata[CustomAdditionalChargeCalculator.AdditionalChargeKey] = 5m;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        price.FinalPrice.Amount.ShouldEqual(17.34M);
    }

    [Test]
    public async Task Can_get_final_product_price_with_discount()
    {
        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.DiscountValidationFlags = DiscountValidationFlags.None;

        var discount1 = new Discount()
        {
            Id = 1,
            Name = "Discount 1",
            DiscountType = DiscountType.AssignedToSkus,
            DiscountAmount = 3,
            DiscountLimitation = DiscountLimitationType.Unlimited
        };

        discount1.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount1);
        _product.HasDiscountsApplied = true;

        DbContext.Discounts.Add(discount1);
        DbContext.Products.Add(_product);
        await DbContext.SaveChangesAsync();

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(9.34M);
    }

    [Test]
    public async Task Can_get_final_product_price_with_special_price()
    {
        _priceCalculationContext.Options.IgnoreOfferPrice = false;

        _priceCalculationContext.Product.SpecialPrice = 10.01M;
        _priceCalculationContext.Product.SpecialPriceStartDateTimeUtc = DateTime.UtcNow.AddDays(-1);
        _priceCalculationContext.Product.SpecialPriceEndDateTimeUtc = DateTime.UtcNow.AddDays(1);

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10.01M);

        // Invalid date
        _product.SpecialPriceStartDateTimeUtc = DateTime.UtcNow.AddDays(1);
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(12.34M);

        // No dates
        _product.SpecialPriceStartDateTimeUtc = null;
        _product.SpecialPriceEndDateTimeUtc = null;
        price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);
        price.FinalPrice.Amount.ShouldEqual(10.01M);
    }

    [Test]
    public async Task Can_get_final_product_price_with_variant_combination_price()
    {
        var combination = new ProductVariantAttributeCombination
        {
            Id = 1,
            Price = 18.90M,
            ProductId = 1,
            IsActive = true
        };

        _priceCalculationContext.AttributeCombination = combination;

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        price.FinalPrice.Amount.ShouldEqual(18.90M);
        _product.Price.ShouldEqual(12.34M);
    }

    [Test]
    public async Task Can_calculate_multiple_product_prices()
    {
        var contexts = new[]
        {
            new PriceCalculationContext(_priceCalculationContext.Product, _priceCalculationContext.Options)
            {
                AttributeCombination = new ProductVariantAttributeCombination
                {
                    Price = 18.90M,
                    IsActive = true
                }
            },
            new PriceCalculationContext(_priceCalculationContext.Product, _priceCalculationContext.Options)
            {
                AttributeCombination = new ProductVariantAttributeCombination
                {
                    Price = 21.50M,
                    IsActive = true
                }
            }
        };

        var prices = await _priceCalcService.CalculatePricesAsync(contexts, DbContext);

        prices.Select(x => x.FinalPrice.Amount).ShouldSequenceEqual([18.90M, 21.50M]);
        _product.Price.ShouldEqual(12.34M);
    }

    [Test]
    public async Task Can_calculate_multiple_product_prices_with_linked_products()
    {
        var linkedProduct = new Product
        {
            Id = 2,
            Name = "Linked product",
            Price = 5M,
            Published = true,
            ProductType = ProductType.SimpleProduct
        };
        var attribute = new ProductVariantAttribute
        {
            Product = _product,
            ProductAttribute = new ProductAttribute { Name = "Linked product" },
            AttributeControlType = AttributeControlType.DropdownList
        };
        var attributeValue = new ProductVariantAttributeValue
        {
            ProductVariantAttribute = attribute,
            Name = "Linked product",
            ValueType = ProductVariantAttributeValueType.ProductLinkage,
            LinkedProductId = linkedProduct.Id,
            Quantity = 2
        };
        attribute.ProductVariantAttributeValues.Add(attributeValue);

        DbContext.Products.AddRange(_product, linkedProduct);
        DbContext.ProductVariantAttributes.Add(attribute);
        await DbContext.SaveChangesAsync();

        var selection = new ProductVariantAttributeSelection(null);
        selection.AddAttributeValue(attribute.Id, attributeValue.Id);
        _priceCalculationContext.AddSelectedAttributes(selection, _product.Id);

        var expectedPrice = new CalculatedPrice(_product);
        var priceCalculationService = new Mock<IPriceCalculationService>();
        priceCalculationService
            .Setup(x => x.CalculatePriceAsync(_priceCalculationContext))
            .ReturnsAsync(expectedPrice);

        var prices = await priceCalculationService.Object.CalculatePricesAsync([_priceCalculationContext], DbContext);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(prices[0], Is.SameAs(expectedPrice));
            Assert.That(_priceCalculationContext.LinkedProducts, Contains.Key(linkedProduct.Id));
            Assert.That(_priceCalculationContext.LinkedProducts[linkedProduct.Id].Price, Is.EqualTo(linkedProduct.Price));
        }
    }

    [Test]
    public async Task Can_get_product_discount()
    {
        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.DiscountValidationFlags = DiscountValidationFlags.None;

        var discount1 = new Discount()
        {
            Id = 1,
            Name = "Discount 1",
            DiscountType = DiscountType.AssignedToSkus,
            DiscountAmount = 3,
            DiscountLimitation = DiscountLimitationType.Unlimited
        };
        discount1.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount1);
        _product.HasDiscountsApplied = true;

        var discount2 = new Discount()
        {
            Id = 2,
            Name = "Discount 2",
            DiscountType = DiscountType.AssignedToSkus,
            DiscountAmount = 4,
            DiscountLimitation = DiscountLimitationType.Unlimited
        };
        discount2.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount2);

        var discount3 = new Discount()
        {
            Id = 3,
            Name = "Discount 3",
            DiscountType = DiscountType.AssignedToOrderSubTotal,
            DiscountAmount = 5,
            DiscountLimitation = DiscountLimitationType.Unlimited,
            RequiresCouponCode = true,
            CouponCode = "SECRET CODE"
        };
        discount3.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount3);

        DbContext.Discounts.Add(discount1);
        DbContext.Discounts.Add(discount2);
        DbContext.Discounts.Add(discount3);
        DbContext.Products.Add(_product);
        await DbContext.SaveChangesAsync();

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        price.DiscountAmount.Amount.ShouldEqual(4);
        price.AppliedDiscounts.FirstOrDefault().ShouldNotBeNull();
        price.AppliedDiscounts.FirstOrDefault().ShouldEqual(discount2);
    }

    [Test]
    public async Task Discount_is_not_applied_to_customer_priced_products()
    {
        _priceCalculationContext.Options.IgnoreDiscounts = false;
        _priceCalculationContext.Options.DiscountValidationFlags = DiscountValidationFlags.None;

        _product.CustomerEntersPrice = true;

        var discount1 = new Discount
        {
            Id = 1,
            Name = "Discount 1",
            DiscountType = DiscountType.AssignedToSkus,
            DiscountAmount = 3,
            DiscountLimitation = DiscountLimitationType.Unlimited
        };
        discount1.AppliedToProducts.Add(_product);
        _product.AppliedDiscounts.Add(discount1);
        _product.HasDiscountsApplied = true;

        DbContext.Discounts.Add(discount1);
        DbContext.Products.Add(_product);
        await DbContext.SaveChangesAsync();

        var price = await _priceCalcService.CalculatePriceAsync(_priceCalculationContext);

        price.DiscountAmount.Amount.ShouldEqual(0);
        price.AppliedDiscounts.FirstOrDefault().ShouldBeNull();
    }

    [Test]
    public async Task Can_get_shopping_cart_item_unitPrice()
    {
        var item = new OrganizedShoppingCartItem(_sci);
        var calculationOptions = _priceCalcService.CreateDefaultOptions(false, _customer, _currency, _productBatchContext);
        var calculationContext = await _priceCalcService.CreateCalculationContextAsync(item, calculationOptions);
        var (unitPrice, _) = await _priceCalcService.CalculateSubtotalAsync(calculationContext);

        unitPrice.FinalPrice.Amount.ShouldEqual(12.34);
    }

    [Test]
    public async Task Can_get_shopping_cart_item_subTotal()
    {
        var item = new OrganizedShoppingCartItem(_sci);
        var calculationOptions = _priceCalcService.CreateDefaultOptions(false, _customer, _currency, _productBatchContext);
        var calculationContext = await _priceCalcService.CreateCalculationContextAsync(item, calculationOptions);
        var (_, subtotal) = await _priceCalcService.CalculateSubtotalAsync(calculationContext);

        subtotal.FinalPrice.Amount.ShouldEqual(24.68);
    }
}
