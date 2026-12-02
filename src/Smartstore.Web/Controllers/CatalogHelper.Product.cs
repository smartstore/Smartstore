using System.Dynamic;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Smartstore.Collections;
using Smartstore.ComponentModel;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Core.Catalog.Pricing;
using Smartstore.Core.Catalog.Products;
using Smartstore.Core.Catalog.Rules;
using Smartstore.Core.Catalog.Search;
using Smartstore.Core.Checkout.Cart;
using Smartstore.Core.Checkout.Tax;
using Smartstore.Core.Content.Media;
using Smartstore.Core.Content.Menus;
using Smartstore.Core.Identity;
using Smartstore.Core.Localization;
using Smartstore.Core.Rules;
using Smartstore.Core.Security;
using Smartstore.Core.Seo;
using Smartstore.Core.Stores;
using Smartstore.Diagnostics;
using Smartstore.Json;
using Smartstore.Utilities;
using Smartstore.Web.Infrastructure.Hooks;
using Smartstore.Web.Models.Catalog;
using Smartstore.Web.Models.Catalog.Mappers;
using Smartstore.Web.Models.Media;
using Smartstore.Web.Rendering.Choices;

namespace Smartstore.Web.Controllers;

public partial class CatalogHelper
{
    public async Task<ProductDetailsModelContext> CreateModelContext(
        Product product,
        ProductVariantQuery query,
        ProductBundleItem bundleItem = null,
        bool isAssociatedProduct = false,
        int? parentProductId = null)
    {
        var customer = _services.WorkContext.CurrentCustomer;
        var store = _services.StoreContext.CurrentStore;

        var ctx = new ProductDetailsModelContext
        {
            Product = product,
            VariantQuery = query,
            HasInitiallySelectedVariants = query.Variants.Count > 0,
            Customer = customer,
            Store = store,
            Currency = _services.WorkContext.WorkingCurrency,
            BatchContext = _productService.CreateProductBatchContext([product], store, customer, false),
            DisplayPrices = await _services.Permissions.AuthorizeAsync(Permissions.Catalog.DisplayPrice),
            IsAssociatedProduct = isAssociatedProduct,
            ProductBundleItem = bundleItem
        };

        if (product.ProductType == ProductType.GroupedProduct)
        {
            ctx.GroupedProductConfiguration = product.GroupedProductConfiguration ?? new();
        }
        else if (isAssociatedProduct)
        {
            ctx.GroupedProductConfiguration = ctx.ParentProduct?.GroupedProductConfiguration;
            if (ctx.GroupedProductConfiguration == null)
            {
                // INFO: associated products that are no longer assigned are still displayed if the search index is not up-to-date.
                // 'product.ParentGroupedProductId' would then be 0 and 'ctx.GroupedProductConfiguration' incorrect.
                // That's why we obtain 'parentProductId' via URL.
                parentProductId ??= product.ParentGroupedProductId;
                if (parentProductId != 0)
                {
                    ctx.GroupedProductConfiguration = (await _db.Products
                        .AsNoTracking()
                        .SelectSummary()
                        .FirstOrDefaultAsync(x => x.Id == parentProductId))
                        ?.GroupedProductConfiguration;
                }
            }

            ctx.GroupedProductConfiguration ??= new();
        }

        return ctx;
    }

    public async Task<ProductDetailsModel> MapProductDetailsPageModelAsync(Product product, ProductVariantQuery query)
    {
        Guard.NotNull(product);

        var ctx = await CreateModelContext(product, query);
        var model = await MapProductDetailsPageModelAsync(ctx);

        // Specifications
        model.SpecificationAttributes = await PrepareProductSpecificationModelAsync(ctx);

        // Reviews
        await PrepareProductReviewsModelAsync(model.ProductReviews, product, 10);

        // Tags
        await PrepareProductTagsModelAsync(model, product);

        // Related products
        await PrepareRelatedProductsModelAsync(model, product);

        // Also purchased products
        await PrepareAlsoPurchasedProductsModelAsync(model, product);

        // Custom mapping
        await MapperFactory.MapWithRegisteredMapperAsync(product, model, BuildMapperParams(ctx, 1));

        return model;
    }

    protected internal virtual async Task<ProductDetailsModel> MapProductDetailsPageModelAsync(ProductDetailsModelContext ctx)
    {
        Guard.NotNull(ctx);

        var language = _services.WorkContext.WorkingLanguage;
        var product = ctx.Product;
        var query = ctx.VariantQuery;
        var batchContext = ctx.BatchContext;
        var isAssociatedProduct = ctx.IsAssociatedProduct;
        var isBundleItem = ctx.ProductBundleItem != null;
        var itemType = isAssociatedProduct ? "associateditem" : (isBundleItem ? "bundleitem" : null);
        var seName = await product.GetActiveSlugAsync();

        using (_services.Chronometer.Step("PrepareProductDetailsPageModel"))
        {
            var model = new ProductDetailsModel
            {
                Id = product.Id,
                Name = product.GetLocalized(x => x.Name),
                ShortDescription = product.GetLocalized(x => x.ShortDescription),
                FullDescription = product.GetLocalized(x => x.FullDescription, detectEmptyHtml: true),
                MetaKeywords = product.GetLocalized(x => x.MetaKeywords),
                MetaDescription = product.GetLocalized(x => x.MetaDescription),
                MetaTitle = product.GetLocalized(x => x.MetaTitle),
                SeName = seName,
                ProductType = product.ProductType,
                VisibleIndividually = product.Visibility != ProductVisibility.Hidden,
                ReviewCount = product.ApprovedTotalReviews,
                DisplayAdminLink = await _services.Permissions.AuthorizeAsync(Permissions.System.AccessBackend, batchContext.Customer),
                Condition = product.Condition,
                ShowCondition = _catalogSettings.ShowProductCondition,
                LocalizedCondition = product.Condition.GetLocalizedEnum(language.Id, false),
                ShowSku = _catalogSettings.ShowProductSku,
                Sku = product.Sku,
                ShowManufacturerPartNumber = _catalogSettings.ShowManufacturerPartNumber,
                DurabilityGuaranteeDurationYears = product.DurabilityGuaranteeDurationYears,
                DisplayProductReviews = _catalogSettings.ShowProductReviewsInProductDetail && product.AllowCustomerReviews,
                ManufacturerPartNumber = product.ManufacturerPartNumber,
                ShowGtin = _catalogSettings.ShowGtin,
                Gtin = product.Gtin,
                StockAvailability = product.FormatStockMessage(_localizationService),
                HasSampleDownload = product.IsDownload && product.HasSampleDownload,
                IsCurrentCustomerRegistered = batchContext.Customer.IsRegistered(),
                IsAssociatedProduct = isAssociatedProduct,
                CompareEnabled = !isAssociatedProduct && _catalogSettings.CompareProductsEnabled,
                TellAFriendEnabled = !isAssociatedProduct && _catalogSettings.EmailAFriendEnabled,
                AskQuestionEnabled = !isAssociatedProduct && _catalogSettings.AskQuestionEnabled,
                ShowProductTags = _catalogSettings.ShowProductTags,
                PictureSize = _mediaSettings.ProductDetailsPictureSize,
                HotlineTelephoneNumber = _contactDataSettings.HotlineTelephoneNumber.NullEmpty(),
                CanonicalUrl = _seoSettings.CanonicalUrlsEnabled ? _urlHelper.RouteUrl("Product", new { seName }, _httpRequest.Scheme) : null,
                UpdateUrl = _urlHelper.Action(nameof(ProductController.UpdateProductDetails), "Product", new
                {
                    itemType,
                    productId = product.Id,
                    parentProductId = ctx.ParentProduct?.Id ?? null,
                    bundleItemId = ctx.ProductBundleItem?.Id ?? 0
                })
            };

            // Determine which description to add to JsonLd, using DescriptionPriority.
            var hasFullDescription = model.FullDescription.HasValue();
            var hasShortDescription = model.ShortDescription.HasValue();

            switch (_seoSettings.ProductDescriptionPriority)
            {
                case ProductDescriptionPriority.FullDescription:
                    model.HasFullDescriptionSchemaProperty = hasFullDescription;
                    model.HasShortDescriptionSchemaProperty = !hasFullDescription;
                    break;
                case ProductDescriptionPriority.ShortDescription:
                    model.HasShortDescriptionSchemaProperty = hasShortDescription;
                    model.HasFullDescriptionSchemaProperty = !hasShortDescription;
                    break;
                case ProductDescriptionPriority.Both:
                    model.HasFullDescriptionSchemaProperty = true;
                    model.HasShortDescriptionSchemaProperty = true;
                    break;
            }

            #region Bundles / Grouped products

            if (product.ProductType == ProductType.GroupedProduct && !isAssociatedProduct)
            {
                model.GroupedProduct = await CreateGroupedProductModelAsync(ctx, 1);
            }
            else if (product.ProductType == ProductType.BundledProduct && !isBundleItem)
            {
                var bundleItems = await batchContext.ProductBundleItems.GetOrLoadAsync(product.Id);
                bundleItems = bundleItems.Where(x => x.Product.CanBeBundleItem()).ToList();

                // Push Ids of bundle items to batch context to save roundtrips
                batchContext.Collect(bundleItems.Select(x => x.ProductId).ToArray());

                foreach (var bundleItem in bundleItems)
                {
                    var bundleItemModel = await MapProductDetailsPageModelAsync(new(ctx)
                    {
                        Product = bundleItem.Product,
                        IsAssociatedProduct = false,
                        ParentProduct = product,
                        ProductBundleItem = bundleItem
                    });

                    bundleItemModel.ShowLegalInfo = false;
                    bundleItemModel.DeliveryTimesPresentation = DeliveryTimesPresentation.None;

                    bundleItemModel.BundleItem.Id = bundleItem.Id;
                    bundleItemModel.BundleItem.Quantity = bundleItem.Quantity;
                    bundleItemModel.BundleItem.HideThumbnail = bundleItem.HideThumbnail;
                    bundleItemModel.BundleItem.Visible = bundleItem.Visible;
                    bundleItemModel.BundleItem.IsBundleItemPricing = bundleItem.BundleProduct.BundlePerItemPricing;

                    var bundleItemName = bundleItem.GetLocalized(x => x.Name);
                    if (bundleItemName.Value.HasValue())
                    {
                        bundleItemModel.Name = bundleItemName;
                    }

                    var bundleItemShortDesc = bundleItem.GetLocalized(x => x.ShortDescription);
                    // INFO: An empty value keeps the product short description as fallback, while whitespace explicitly suppresses it.
                    if (!string.IsNullOrEmpty(bundleItemShortDesc.Value))
                    {
                        bundleItemModel.ShortDescription = bundleItemShortDesc.Value.HasValue() ? bundleItemShortDesc : null;
                    }

                    model.BundledItems.Add(bundleItemModel);
                }
            }

            #endregion

            #region Template

            var templateCacheKey = string.Format(ModelCacheInvalidator.PRODUCT_TEMPLATE_MODEL_KEY, product.ProductTemplateId);
            model.ProductTemplateViewPath = await _services.Cache.GetAsync(templateCacheKey, async () =>
            {
                var template = await _db.ProductTemplates.FindByIdAsync(product.ProductTemplateId, false)
                    ?? await _db.ProductTemplates.AsNoTracking().OrderBy(x => x.DisplayOrder).FirstOrDefaultAsync();

                return template.ViewPath;
            });

            #endregion

            #region Brands

            if (_catalogSettings.ShowManufacturerInProductDetail)
            {
                var brands = _db.IsCollectionLoaded(product, x => x.ProductManufacturers)
                    ? product.ProductManufacturers
                    : await batchContext.ProductManufacturers.GetOrLoadAsync(product.Id);

                model.Brands = await PrepareBrandOverviewModelAsync(brands, null, _catalogSettings.ShowManufacturerPicturesInProductDetail);
            }

            #endregion

            #region Review overview

            var review = model.ReviewOverview;
            review.ProductId = product.Id;
            review.RatingSum = product.ApprovedRatingSum;
            review.TotalReviews = product.ApprovedTotalReviews;
            review.AllowCustomerReviews = product.AllowCustomerReviews;

            if (product.AllowCustomerReviews
                && _rewardPointsSettings.Enabled
                && _rewardPointsSettings.ShowPointsForProductReview
                && _rewardPointsSettings.PointsForProductReview > 0)
            {
                var rewardAmountBase = _orderCalculationService.Value.ConvertRewardPointsToAmount(_rewardPointsSettings.PointsForProductReview);

                review.Reward = new()
                {
                    Points = _rewardPointsSettings.PointsForProductReview,
                    Amount = _currencyService.ConvertFromPrimaryCurrency(rewardAmountBase.Amount, _services.WorkContext.WorkingCurrency)
                };
            }

            #endregion

            #region Giftcard

            // Get gift card values from query string.
            if (product.IsGiftCard)
            {
                model.GiftCard.RecipientName = query.GetGiftCardValue(product.Id, 0, "RecipientName");
                model.GiftCard.RecipientEmail = query.GetGiftCardValue(product.Id, 0, "RecipientEmail");
                model.GiftCard.SenderName = query.GetGiftCardValue(product.Id, 0, "SenderName");
                model.GiftCard.SenderEmail = query.GetGiftCardValue(product.Id, 0, "SenderEmail");
                model.GiftCard.Message = query.GetGiftCardValue(product.Id, 0, "Message");
            }

            #endregion

            #region Stock subscription

            if (product.ManageInventoryMethod == ManageInventoryMethod.ManageStock &&
                 product.BackorderMode == BackorderMode.NoBackorders &&
                 product.AllowBackInStockSubscriptions &&
                 product.StockQuantity <= 0)
            {
                // Out of stock.
                model.DisplayBackInStockSubscription = true;
                model.BackInStockAlreadySubscribed = await _stockSubscriptionService.IsSubscribedAsync(product, batchContext.Customer, batchContext.Store.Id);
            }

            #endregion

            // ----> Core mapper <------
            await PrepareProductDetailModelAsync(model, ctx, 1);

            #region Action items

            if (model.HasSampleDownload)
            {
                model.ActionItems["sample"] = new ProductDetailsModel.ActionItemModel
                {
                    Key = "sample",
                    Title = T("Products.DownloadSample"),
                    CssClass = "action-download-sample",
                    Icon = "download",
                    Href = _urlHelper.Action("Sample", "Download", new { productId = model.Id }),
                    IsPrimary = true,
                    PrimaryActionColor = "light"
                };
            }

            if (!model.AddToCart.DisableWishlistButton && model.ProductType != ProductType.GroupedProduct)
            {
                model.ActionItems["wishlist"] = new ProductDetailsModel.ActionItemModel
                {
                    Key = "wishlist",
                    Title = T("ShoppingCart.AddToWishlist.Short"),
                    Tooltip = T("ShoppingCart.AddToWishlist"),
                    CssClass = "ajax-cart-link action-add-to-wishlist",
                    Icon = "heart",
                    Href = _urlHelper.Action("AddProduct", "ShoppingCart", new { productId = model.Id, shoppingCartTypeId = (int)ShoppingCartType.Wishlist })
                };
            }

            if (model.CompareEnabled)
            {
                model.ActionItems["compare"] = new ProductDetailsModel.ActionItemModel
                {
                    Key = "compare",
                    Title = T("Common.Shopbar.Compare"),
                    Tooltip = T("Products.Compare.AddToCompareList"),
                    CssClass = "action-compare ajax-cart-link",
                    Icon = "compare",
                    Href = _urlHelper.Action("AddProductToCompare", "Catalog", new { id = model.Id })
                };
            }

            if (model.AskQuestionEnabled && !model.Price.CallForPrice)
            {
                model.ActionItems["ask"] = new ProductDetailsModel.ActionItemModel
                {
                    Key = "ask",
                    Title = T("Products.AskQuestion.Short"),
                    Tooltip = T("Products.AskQuestion"),
                    CssClass = "action-ask-question",
                    Icon = "chat-question",
                    Href = _urlHelper.Action("AskQuestion", new { id = model.Id })
                };
            }

            if (model.TellAFriendEnabled)
            {
                model.ActionItems["tell"] = new ProductDetailsModel.ActionItemModel
                {
                    Key = "tell",
                    Title = T("Products.EmailAFriend"),
                    CssClass = "action-tell",
                    Icon = "megaphone",
                    Href = _urlHelper.Action("EmailAFriend", new { id = model.Id })
                };
            }

            #endregion

            #region Media

            ICollection<int> combinationFileIds = null;
            ProductVariantAttributeCombination combination = null;

            if (ctx.ProductBundleItem == null)
            {
                combinationFileIds = await _productAttributeService.GetAttributeCombinationFileIdsAsync(product);
                combination ??= model.SelectedCombination;
            }

            var productMediaFiles = _db.IsCollectionLoaded(product, x => x.ProductMediaFiles)
                ? product.ProductMediaFiles
                : await batchContext.ProductMediaFiles.GetOrLoadAsync(product.Id);

            var files = productMediaFiles
                .Where(x => x.MediaFile != null)
                .Select(x => _mediaService.ConvertMediaFile(x.MediaFile))
                .ToList();

            if (product.HasPreviewPicture && files.Count > 1)
            {
                files.RemoveAt(0);
            }

            model.MediaGalleryModel = PrepareProductDetailsMediaGalleryModel(
                ctx,
                files,
                model.Name,
                combinationFileIds,
                isAssociatedProduct,
                combination);

            #endregion

            return model;
        }
    }

    public async Task PrepareProductDetailModelAsync(
        ProductDetailsModel model,
        ProductDetailsModelContext ctx,
        int selectedQuantity = 1,
        bool callCustomMapper = false)
    {
        Guard.NotNull(model);
        Guard.NotNull(ctx);

        var product = ctx.Product;

        // Early, multiple required model properties.
        model.IsBundlePart = product.ProductType != ProductType.BundledProduct && ctx.ProductBundleItem != null;
        model.SeName ??= await product.GetActiveSlugAsync();

        // Attributes and attribute combination
        await PrepareProductAttributesModelAsync(model, ctx, selectedQuantity);

        // Weight requires merge with attribute combination.
        model.WeightValue = product.Weight + model.ProductVariantAttributes
            .Where(x => x.IsActive)
            .SelectMany(x => x.Values)
            .OfType<ProductDetailsModel.ProductVariantAttributeValueModel>()
            .Where(x => x.IsPreSelected)
            .Sum(x => x.ProductAttributeValue.WeightAdjustment);

        // Price
        await PrepareProductPriceModelAsync(model, ctx, selectedQuantity);

        // General properties (must come after price mapping)
        await PrepareProductPropertiesModelAsync(model, ctx);

        // AddToCart
        // INFO: must be executed after PrepareProductPriceModelAsync.
        await PrepareProductCartModelAsync(model, ctx, selectedQuantity);

        // GiftCards
        PrepareProductGiftCardsModel(model, ctx);

        // Custom mapping
        if (callCustomMapper)
        {
            await MapperFactory.MapWithRegisteredMapperAsync(product, model, BuildMapperParams(ctx, selectedQuantity));
        }

        _services.DisplayControl.Announce(product);
    }

    public async Task<GroupedProductModel> CreateGroupedProductModelAsync(ProductDetailsModelContext ctx, int pageIndex, string term = null)
    {
        Guard.IsTrue(ctx?.Product?.ProductType == ProductType.GroupedProduct);

        pageIndex = Math.Max(0, pageIndex - 1);

        var language = _workContext.WorkingLanguage;
        var product = ctx.Product;
        var batchContext = ctx.BatchContext;
        var config = ctx.GroupedProductConfiguration;
        var pageSize = config.PageSize ?? _catalogSettings.AssociatedProductsPageSize;
        var searchFields = term.HasValue() && term.Length >= _searchSettings.InstantSearchTermMinLength
            ? _searchSettings.GetSearchFields(true).ToArray()
            : null;

        var query = new CatalogSearchQuery(searchFields, searchFields != null ? term : null)
            .BuildFacetMap(false)
            .Slice(pageIndex * pageSize, pageSize)
            .VisibleOnly(batchContext.Customer)
            .HasStoreId(batchContext.Store.Id)
            .HasParentGroupedProduct(product.Id);
        var searchResult = await _catalogSearchService.SearchAsync(query);

        ctx.AssociatedProducts = await searchResult.GetHitsAsync();

        // Push IDs of associated products to batch context to avoid roundtrips.
        batchContext.Collect(ctx.AssociatedProducts.Select(x => x.Id).ToArray());

        var associatedProducts = await ctx.AssociatedProducts
            .SelectAwait(x => MapProductDetailsPageModelAsync(new(ctx)
            {
                Product = x,
                IsAssociatedProduct = true,
                ParentProduct = product,
                ProductBundleItem = null
            }))
            .ToListAsync();

        return new()
        {
            Id = product.Id,
            Configuration = config,
            Products = associatedProducts.ToPagedList(pageIndex, pageSize, searchResult.TotalHitsCount),
            AssociatedProductsTitle = config.Titles?.Get(language.LanguageCulture).NullEmpty()
                ?? config.Titles?.Get(string.Empty).NullEmpty()
                ?? _catalogSettings.GetLocalizedSetting(x => x.AssociatedProductsTitle),
        };
    }

    #region Helper methods

    protected internal async Task PrepareProductAttributesModelAsync(ProductDetailsModel model, ProductDetailsModelContext ctx, int selectedQuantity)
    {
        var product = ctx.Product;

        if (product.ProductType == ProductType.BundledProduct)
        {
            // Bundles don't have attributes.
            return;
        }

        using var chronometer = _services.Chronometer.Step("PrepareProductAttributesModel");

        var productBundleItem = ctx.ProductBundleItem;
        var isBundlePricing = productBundleItem != null && !productBundleItem.BundleProduct.BundlePerItemPricing;
        var attributes = await ctx.BatchContext.Attributes.GetOrLoadAsync(product.Id);

        ctx.VariantEvaluation = await PrepareProductVariantEvaluationAsync(ctx, attributes, selectedQuantity);

        var linkedProducts = new Dictionary<int, Product>();
        var linkedMediaFiles = new Multimap<int, ProductMediaFile>();
        // Key: ProductVariantAttributeValue.Id, value: attribute price adjustment.
        Dictionary<int, CalculatedPriceAdjustment> priceAdjustments = [];

        if (ctx.DisplayPrices
            && !isBundlePricing
            && !product.CallForPrice
            && _priceSettings.ShowVariantCombinationPriceAdjustment)
        {
            var pricingOptions = _priceCalculationService.CreateDefaultOptions(false, ctx.Customer, null, ctx.BatchContext);
            pricingOptions.DeterminePriceAdjustments = true;
            pricingOptions.TaxFormat = null;

            var pricingContext = new PriceCalculationContext(product, selectedQuantity, pricingOptions)
            {
                AssociatedProducts = ctx.AssociatedProducts,
                BundleItem = productBundleItem
            };

            var price = await _priceCalculationService.CalculatePriceAsync(pricingContext);
            priceAdjustments = price.AttributePriceAdjustments.ToDictionarySafe(x => x.AttributeValue.Id);
        }

        var linkedProductIds = attributes
            .SelectMany(x => x.ProductVariantAttributeValues)
            .Where(x => x.ValueType == ProductVariantAttributeValueType.ProductLinkage && x.LinkedProductId != 0)
            .Select(x => x.LinkedProductId)
            .Distinct()
            .ToArray();

        if (linkedProductIds.Length > 0)
        {
            linkedProducts = await _db.Products
                .AsNoTracking()
                .Where(x => linkedProductIds.Contains(x.Id) && x.Visibility != ProductVisibility.Hidden)
                .ToDictionaryAsync(x => x.Id);

            if (_catalogSettings.ShowLinkedAttributeValueImage)
            {
                linkedMediaFiles = (await _db.ProductMediaFiles
                    .AsNoTracking()
                    .Include(x => x.MediaFile)
                    .Where(x => linkedProductIds.Contains(x.ProductId))
                    .OrderBy(x => x.ProductId)
                    .ThenBy(x => x.DisplayOrder)
                    .ToListAsync())
                    .ToMultimap(x => x.ProductId, x => x);
            }
        }

        foreach (var attribute in attributes)
        {
            var attributeModel = await CreateProductVariantAttributeModel(
                attribute,
                linkedProducts,
                priceAdjustments,
                linkedMediaFiles,
                ctx);

            model.ProductVariantAttributes.Add(attributeModel);
        }

        if (ctx.VariantEvaluation.HasSelection)
        {
            // Apply attribute combination if any.
            await PrepareProductAttributeCombinationsModelAsync(model, ctx);
        }
    }

    private async Task<ProductDetailsModel.ProductVariantAttributeModel> CreateProductVariantAttributeModel(
        ProductVariantAttribute attribute,
        Dictionary<int, Product> linkedProducts,
        Dictionary<int, CalculatedPriceAdjustment> priceAdjustments,
        Multimap<int, ProductMediaFile> linkedMediaFiles,
        ProductDetailsModelContext ctx)
    {
        var query = ctx.VariantQuery;
        var product = ctx.Product;
        var productBundleItem = ctx.ProductBundleItem;
        var bundleItemId = productBundleItem?.Id ?? 0;
        var isBundlePricing = productBundleItem != null && !productBundleItem.BundleProduct.BundlePerItemPricing;
        var attributeModel = new ProductDetailsModel.ProductVariantAttributeModel
        {
            Id = attribute.Id,
            ProductId = attribute.ProductId,
            BundleItemId = bundleItemId,
            ProductAttributeId = attribute.ProductAttributeId,
            ProductAttribute = attribute,
            Alias = attribute.ProductAttribute.Alias,
            Name = attribute.ProductAttribute.GetLocalized(x => x.Name),
            Description = attribute.ProductAttribute.GetLocalized(x => x.Description),
            TextPrompt = attribute.TextPrompt,
            CustomData = attribute.CustomData,
            IsRequired = attribute.IsRequired,
            AttributeControlType = attribute.AttributeControlType,
            AllowedFileExtensions = _catalogSettings.FileUploadAllowedExtensions
        };

        if (attribute.AttributeControlType == AttributeControlType.Boxes)
        {
            attributeModel.SwatchSize = productBundleItem != null
                ? SwatchSize.Small
                : attribute.SwatchSize ?? attribute.ProductAttribute.SwatchSize ?? _catalogSettings.DefaultSwatchSize;
            attributeModel.SwatchAspectRatio = Math.Max(attribute.SwatchAspectRatio ?? attribute.ProductAttribute.SwatchAspectRatio, 0);
            attributeModel.SwatchShape = attribute.SwatchShape ?? attribute.ProductAttribute.SwatchShape ?? _catalogSettings.DefaultSwatchShape;
            attributeModel.ShowValueNameInSwatch = attribute.ShowValueNameInSwatch ?? attribute.ProductAttribute.ShowValueNameInSwatch;
            attributeModel.SwatchPriceDisplay = attribute.SwatchPriceDisplay ?? attribute.ProductAttribute.SwatchPriceDisplay;
        }

        // Copy queried variant data (entered by customer) to model.
        if (query.Variants.Count > 0)
        {
            var selectedAttribute = query.Variants.FirstOrDefault(x =>
                x.ProductId == product.Id &&
                x.BundleItemId == bundleItemId &&
                x.AttributeId == attribute.ProductAttributeId &&
                x.VariantAttributeId == attribute.Id);

            if (selectedAttribute != null)
            {
                switch (attribute.AttributeControlType)
                {
                    case AttributeControlType.Datepicker:
                        if (selectedAttribute.Date.HasValue)
                        {
                            attributeModel.SelectedDate = selectedAttribute.Date;
                        }
                        break;
                    case AttributeControlType.FileUpload:
                        attributeModel.UploadedFileGuid = selectedAttribute.Value;

                        if (selectedAttribute.Value.HasValue() && Guid.TryParse(selectedAttribute.Value, out var guid))
                        {
                            var mediaFile = await _db.Downloads
                                .AsNoTracking()
                                .Where(x => x.DownloadGuid == guid)
                                .Select(x => x.MediaFile)
                                .FirstOrDefaultAsync();

                            attributeModel.UploadedFileName = mediaFile.Name;

                            var mediaFileInfo = _mediaService.ConvertMediaFile(mediaFile);
                            attributeModel.CustomProperties["UploadedFileInfo"] = JsonSerializer.Serialize(mediaFileInfo, SmartJsonOptions.Default);
                        }
                        break;
                    case AttributeControlType.TextBox:
                    case AttributeControlType.MultilineTextbox:
                        attributeModel.TextValue = selectedAttribute.Value;
                        break;
                }
            }
        }

        if (attribute.IsListTypeAttribute())
        {
            var valuesModels = await attribute.ProductVariantAttributeValues
                .SelectAwait(async val =>
                {
                    if (productBundleItem?.IsFilteredOut(val, out _) ?? false)
                    {
                        return null;
                    }

                    var m = new ProductDetailsModel.ProductVariantAttributeValueModel
                    {
                        Id = val.Id,
                        ProductAttributeValue = val,
                        Name = val.GetLocalized(x => x.Name),
                        Alias = val.Alias,
                        Color = val.Color,
                        IsPreSelected = val.IsPreSelected,
                        DisplayOrder = val.DisplayOrder
                    };

                    if (!val.AdditionalColors.IsNullOrEmpty())
                    {
                        m.AdditionalColors.AddRange(val.AdditionalColors);
                    }

                    if (val.ValueType == ProductVariantAttributeValueType.ProductLinkage &&
                        linkedProducts.TryGetValue(val.LinkedProductId, out var linkedProduct))
                    {
                        m.SeName = await linkedProduct.GetActiveSlugAsync();
                    }

                    if (ctx.DisplayPrices && !isBundlePricing)
                    {
                        if (priceAdjustments.TryGetValue(val.Id, out var priceAdjustment) && priceAdjustment.Price != 0)
                        {
                            m.PriceAdjustment = priceAdjustment.Price;
                        }

                        // Apply evaluated candidate price.
                        if (attributeModel.SwatchPriceDisplay == SwatchPriceDisplayMode.FinalPrice
                            && ctx.VariantEvaluation.Prices.TryGetValue(val.Id, out var price)
                            && price.PricingType == PricingType.Calculated)
                        {
                            m.SwatchPrice = price.FinalPrice;

                            if (price.Saving.HasSaving && price.RegularPrice != null)
                            {
                                m.SwatchComparePrice = price.RegularPrice.Value;
                            }
                            else if (price.RetailPrice != null && (price.RegularPrice == null || _priceSettings.AlwaysDisplayRetailPrice))
                            {
                                m.SwatchComparePrice = price.RetailPrice.Value;
                            }

                            if (product.BasePriceEnabled && m.SwatchPrice.Value != 0)
                            {
                                m.SwatchBasePriceInfo = _priceCalculationService.GetBasePriceInfo(
                                    product,
                                    m.SwatchPrice.Value,
                                    m.SwatchPrice.Value.Currency,
                                    null,
                                    false,
                                    false);
                            }
                        }

                        if (_catalogSettings.ShowLinkedAttributeValueQuantity && val.ValueType == ProductVariantAttributeValueType.ProductLinkage)
                        {
                            m.QuantityInfo = val.Quantity;
                        }
                    }

                    if (_catalogSettings.ShowLinkedAttributeValueImage && val.ValueType == ProductVariantAttributeValueType.ProductLinkage)
                    {
                        var file = linkedMediaFiles.ContainsKey(val.LinkedProductId)
                            ? linkedMediaFiles[val.LinkedProductId].FirstOrDefault()?.MediaFile
                            : null;
                        if (file != null)
                        {
                            m.ImageUrl = _mediaService.GetUrl(file, _mediaSettings.VariantValueThumbPictureSize, null, false);
                        }
                    }
                    else if (val.MediaFileId != 0)
                    {
                        m.ImageUrl = await _mediaService.GetUrlAsync(val.MediaFileId, _mediaSettings.VariantValueThumbPictureSize, null, false);
                    }

                    return m;
                })
                .Where(x => x != null)
                .ToListAsync();

            attributeModel.Values = [.. valuesModels
                    .Select(x => (ChoiceItemModel)x)
                    .OrderBy(x => x.DisplayOrder)
                    .ThenNaturalBy(_catalogSettings.SortAttributesNaturally ? x => x.Name : null)];
        }

        return attributeModel;
    }

    protected virtual async Task<ProductVariantEvaluation> PrepareProductVariantEvaluationAsync(
        ProductDetailsModelContext ctx,
        ICollection<ProductVariantAttribute> attributes,
        int selectedQuantity)
    {
        var product = ctx.Product;
        var query = ctx.VariantQuery;
        var bundleItemId = ctx.ProductBundleItem?.Id ?? 0;

        if (query.VariantCombinationId == 0)
        {
            AddPreselectedAttributeValues(query, attributes, product.Id, bundleItemId, ctx.ProductBundleItem);
        }

        var hasSelection = query.VariantCombinationId != 0 || query.Variants.Count > 0;
        ProductVariantAttributeSelection selection;

        if (query.VariantCombinationId != 0)
        {
            var selectedCombination = await _db.ProductVariantAttributeCombinations.FindByIdAsync(query.VariantCombinationId, false);
            selection = new ProductVariantAttributeSelection(selectedCombination?.RawAttributes);
        }
        else if (hasSelection)
        {
            (selection, _) = await _productAttributeMaterializer.CreateAttributeSelectionAsync(
                query,
                attributes,
                product.Id,
                bundleItemId);
        }
        else
        {
            selection = new(null);
        }

        var unfilteredSelection = new ProductVariantAttributeSelection(selection.AsJson());
        var ruleProvider = _ruleProviderFactory.GetProvider<IAttributeRuleProvider>(
            RuleScope.ProductAttribute,
            new AttributeRuleProviderContext(product.Id) { BatchContext = ctx.BatchContext });

        ProductVariantAttributeCombination combination = null;
        int[] inactiveAttributeIds = [];

        if (hasSelection)
        {
            var inactiveAttributes = await ruleProvider.GetInactiveAttributesAsync(product, selection);
            inactiveAttributeIds = inactiveAttributes.Select(x => x.Id).ToArray();

            if (inactiveAttributeIds.Length > 0)
            {
                selection.RemoveAttributes(inactiveAttributeIds);
            }

            combination = await _productAttributeMaterializer.FindAttributeCombinationAsync(product.Id, selection);
        }

        var candidates = await PrepareProductVariantCandidatesAsync(ctx, attributes, unfilteredSelection, ruleProvider);
        var prices = await CalculateProductVariantPricesAsync(ctx, candidates, selectedQuantity);

        return new()
        {
            HasSelection = hasSelection,
            Selection = selection,
            UnfilteredSelection = unfilteredSelection,
            SelectedValues = selection.MaterializeProductVariantAttributeValues(attributes).ToArray(),
            InactiveAttributeIds = inactiveAttributeIds,
            Combination = combination,
            Candidates = candidates,
            Prices = prices
        };
    }

    protected virtual async Task<IReadOnlyCollection<ProductVariantCandidate>> PrepareProductVariantCandidatesAsync(
        ProductDetailsModelContext ctx,
        ICollection<ProductVariantAttribute> attributes,
        ProductVariantAttributeSelection selection,
        IAttributeRuleProvider ruleProvider)
    {
        var product = ctx.Product;
        var productBundleItem = ctx.ProductBundleItem;
        var isBundlePricing = productBundleItem != null && !productBundleItem.BundleProduct.BundlePerItemPricing;

        if (!ctx.DisplayPrices || isBundlePricing || product.CallForPrice)
        {
            return [];
        }

        var priceAttributes = attributes
            .Where(x => x.AttributeControlType == AttributeControlType.Boxes
                && (x.SwatchPriceDisplay ?? x.ProductAttribute.SwatchPriceDisplay) == SwatchPriceDisplayMode.FinalPrice)
            .ToArray();

        if (priceAttributes.Length == 0)
        {
            return [];
        }

        var combinations = await ctx.BatchContext.AttributeCombinations.GetOrLoadAsync(product.Id);
        var combinationsByHashCode = combinations.ToMultimap(x => x.HashCode, x => x);
        var nonListAttributeIds = attributes.Where(x => !x.IsListTypeAttribute()).Select(x => x.Id).ToArray();
        var requiredAttributes = attributes.Where(x => x.IsRequired).ToArray();
        var candidates = new List<ProductVariantCandidate>();

        foreach (var attribute in priceAttributes)
        {
            foreach (var value in attribute.ProductVariantAttributeValues)
            {
                if (productBundleItem?.IsFilteredOut(value, out _) ?? false)
                {
                    continue;
                }

                var candidate = new ProductVariantAttributeSelection(selection.AsJson());
                candidate.RemoveAttribute(value.ProductVariantAttributeId);
                candidate.AddAttributeValue(value.ProductVariantAttributeId, value.Id);

                var inactiveAttributes = await ruleProvider.GetInactiveAttributesAsync(product, candidate);
                var inactiveAttributeIds = inactiveAttributes.Select(x => x.Id).ToHashSet();

                if (inactiveAttributeIds.Contains(attribute.Id))
                {
                    continue;
                }

                candidate.RemoveAttributes(inactiveAttributeIds);

                var hasMissingRequiredAttribute = requiredAttributes.Any(x =>
                    !inactiveAttributeIds.Contains(x.Id) && !(candidate.GetAttributeValues(x.Id)?.Any() ?? false));

                if (hasMissingRequiredAttribute)
                {
                    continue;
                }

                // Keep every candidate for extensions, but avoid copying selections when there is nothing to match.
                ProductVariantAttributeCombination combination = null;
                if (combinationsByHashCode.Count > 0)
                {
                    // Hashing and equality only read the selection. Copy only when removing non-list attributes,
                    // so the candidate retains those values for pricing and downstream consumers.
                    var combinationSelection = candidate;
                    if (nonListAttributeIds.Length > 0)
                    {
                        combinationSelection = new ProductVariantAttributeSelection(candidate.AsJson());
                        combinationSelection.RemoveAttributes(nonListAttributeIds);
                    }

                    if (combinationsByHashCode.TryGetValues(combinationSelection.GetHashCode(), out var matchingCombinations))
                    {
                        combination = matchingCombinations.FirstOrDefault(x => x.AttributeSelection.Equals(combinationSelection));
                    }
                }

                candidates.Add(new()
                {
                    AttributeValue = value,
                    Selection = candidate,
                    Combination = combination
                });
            }
        }

        return candidates;
    }

    protected virtual void AddPreselectedAttributeValues(
        ProductVariantQuery query,
        IEnumerable<ProductVariantAttribute> attributes,
        int productId,
        int bundleItemId,
        ProductBundleItem bundleItem)
    {
        foreach (var attribute in attributes.Where(x => x.IsListTypeAttribute()))
        {
            ProductVariantAttributeValue bundleDefaultValue = null;
            var availableValues = new List<ProductVariantAttributeValue>();

            foreach (var value in attribute.ProductVariantAttributeValues)
            {
                ProductBundleItemAttributeFilter attributeFilter = null;
                if (bundleItem?.IsFilteredOut(value, out attributeFilter) ?? false)
                {
                    continue;
                }

                availableValues.Add(value);

                if (bundleDefaultValue == null && attributeFilter?.IsPreSelected == true)
                {
                    bundleDefaultValue = value;
                }
            }

            IEnumerable<ProductVariantAttributeValue> selectedValues = bundleDefaultValue != null
                ? [bundleDefaultValue]
                : availableValues.Where(x => x.IsPreSelected);

            foreach (var value in selectedValues)
            {
                query.AddVariant(new()
                {
                    Value = value.Id.ToString(),
                    ProductId = productId,
                    BundleItemId = bundleItemId,
                    AttributeId = attribute.ProductAttributeId,
                    VariantAttributeId = attribute.Id,
                    Alias = attribute.ProductAttribute.Alias,
                    ValueAlias = value.Alias
                });
            }
        }
    }

    protected async Task PrepareProductAttributeCombinationsModelAsync(ProductDetailsModel model, ProductDetailsModelContext ctx)
    {
        using var chronometer = _services.Chronometer.Step("PrepareProductAttributeCombinationsModel");

        var product = ctx.Product;
        var productBundleItem = ctx.ProductBundleItem;
        var isBundlePricing = productBundleItem != null && !productBundleItem.BundleProduct.BundlePerItemPricing;
        var checkAvailability = product.AttributeChoiceBehaviour == AttributeChoiceBehaviour.GrayOutUnavailable;
        var attributes = await ctx.BatchContext.Attributes.GetOrLoadAsync(product.Id);
        var evaluation = ctx.VariantEvaluation;

        var res = new Dictionary<string, LocalizedString>(StringComparer.OrdinalIgnoreCase)
        {
            { "Products.Availability.IsNotActive", T("Products.Availability.IsNotActive") },
            { "Products.Availability.OutOfStock", T("Products.Availability.OutOfStock") },
            { "Products.Availability.Backordering", T("Products.Availability.Backordering") }
        };

        if (evaluation.InactiveAttributeIds.Count > 0)
        {
            // Hide inactive attributes on product page.
            model.ProductVariantAttributes
                .Where(x => evaluation.InactiveAttributeIds.Contains(x.Id))
                .Each(x => x.IsActive = false);
        }

        var selectedValues = evaluation.SelectedValues;
        var selectedValueIds = selectedValues.Select(x => x.Id).ToArray();

        if (isBundlePricing)
        {
            model.AttributeInfo = await _productAttributeFormatter.FormatAttributesAsync(
                evaluation.Selection,
                product,
                ProductAttributeFormatOptions.PlainText,
                ctx.Customer);
        }

        model.SelectedCombination = evaluation.Combination;
        model.ProductUrl = await _productUrlHelper.GetProductPathAsync(product.Id, model.SeName, evaluation.Selection);

        if ((model.SelectedCombination != null && !model.SelectedCombination.IsActive) ||
            (product.AttributeCombinationRequired && model.SelectedCombination == null))
        {
            model.IsAvailable = false;
            model.StockAvailability = res["Products.Availability.IsNotActive"];
        }

        // INFO: MergeWithCombination is required to apply attribute combination prices
        // and for product.IsAvailableByStock() call in PrepareProductPropertiesModelAsync.
        product.MergeWithCombination(model.SelectedCombination);

        foreach (var attribute in model.ProductVariantAttributes.Where(x => x.IsActive))
        {
            var updatePreselection = selectedValueIds.Length > 0 && selectedValueIds.Intersect(attribute.Values.Select(x => x.Id)).Any();

            foreach (var value in attribute.Values.Cast<ProductDetailsModel.ProductVariantAttributeValueModel>())
            {
                // Explicitly selected values always discards values preselected by merchant.
                var isSelected = selectedValueIds.Contains(value.Id);

                if (updatePreselection)
                {
                    value.IsPreSelected = isSelected;
                }

                if (!_priceSettings.ShowVariantCombinationPriceAdjustment)
                {
                    value.PriceAdjustment = null;
                }

                if (checkAvailability)
                {
                    var availabilityInfo = await _productAttributeMaterializer.IsCombinationAvailableAsync(
                        product,
                        attributes,
                        selectedValues,
                        value.ProductAttributeValue);

                    if (availabilityInfo != null)
                    {
                        value.IsUnavailable = true;

                        // Set title attribute for unavailable option.
                        if (product.DisplayStockAvailability && availabilityInfo.IsOutOfStock && availabilityInfo.IsActive)
                        {
                            value.Title = product.BackorderMode == BackorderMode.NoBackorders || product.BackorderMode == BackorderMode.AllowQtyBelow0
                                ? res["Products.Availability.OutOfStock"]
                                : res["Products.Availability.Backordering"];
                        }
                        else
                        {
                            value.Title = res["Products.Availability.IsNotActive"];
                        }
                    }
                }
            }
        }
    }

    protected async Task PrepareProductPropertiesModelAsync(ProductDetailsModel model, ProductDetailsModelContext ctx)
    {
        using var chronometer = _services.Chronometer.Step("PrepareProductPropertiesModel");

        var store = ctx.Store;
        var customer = ctx.Customer;
        var currency = ctx.Currency;
        var product = ctx.Product;
        var productBundleItem = ctx.ProductBundleItem;
        var isBundle = product.ProductType == ProductType.BundledProduct;
        var hasSelectedAttributes = ctx.VariantEvaluation?.Selection.AttributesMap.Any() ?? false;

        if ((productBundleItem != null && !productBundleItem.BundleProduct.BundlePerItemShoppingCart) ||
            (product.ManageInventoryMethod == ManageInventoryMethod.ManageStockByAttributes && !hasSelectedAttributes))
        {
            // Cases where stock inventory is not functional (what ShoppingCartService.GetStandardWarnings and ProductService.AdjustInventory does not handle).
            model.IsAvailable = true;

            product = _db.FindTracked<Product>(product.Id) ?? product;
            var collectionLoaded = _db.IsCollectionLoaded(product, x => x.ProductVariantAttributeCombinations, out var collectionEntry);

            var hasAttributeCombinations = collectionLoaded
                ? product.ProductVariantAttributeCombinations.Count > 0
                : await collectionEntry.Query().AnyAsync();

            model.StockAvailability = !hasAttributeCombinations ? product.FormatStockMessage(_localizationService) : string.Empty;
        }
        else if (model.IsAvailable)
        {
            model.IsAvailable = product.IsAvailableByStock();
            model.StockAvailability = product.FormatStockMessage(_localizationService);
        }

        model.Id = product.Id;
        model.Name = product.GetLocalized(x => x.Name);
        model.Condition = product.Condition;
        model.ShowCondition = _catalogSettings.ShowProductCondition;
        model.LocalizedCondition = product.Condition.GetLocalizedEnum(_services.WorkContext.WorkingLanguage.Id);
        model.ShowSku = _catalogSettings.ShowProductSku;
        model.Sku = product.Sku;
        model.ShortDescription = product.GetLocalized(x => x.ShortDescription);
        model.FullDescription = product.GetLocalized(x => x.FullDescription, detectEmptyHtml: true);
        model.MetaKeywords = product.GetLocalized(x => x.MetaKeywords);
        model.MetaDescription = product.GetLocalized(x => x.MetaDescription);
        model.MetaTitle = product.GetLocalized(x => x.MetaTitle);
        model.ShowManufacturerPartNumber = _catalogSettings.ShowManufacturerPartNumber;
        model.ManufacturerPartNumber = product.ManufacturerPartNumber;
        model.DurabilityGuaranteeDurationYears = product.DurabilityGuaranteeDurationYears;
        model.ShowDimensions = _catalogSettings.ShowDimensions;
        model.ShowWeight = _catalogSettings.ShowWeight;
        model.ShowGtin = _catalogSettings.ShowGtin;
        model.Gtin = product.Gtin;
        model.HasSampleDownload = product.IsDownload && product.HasSampleDownload;
        model.IsCurrentCustomerRegistered = customer.IsRegistered();
        model.IsBasePriceEnabled = product.BasePriceEnabled && !(isBundle && product.BundlePerItemPricing);
        model.LegalInfo = await GetLegalInfo(product, customer, store, model.Price.ShippingSurcharge);
        model.ShowLegalInfo = !model.IsBundlePart && model.LegalInfo.HasValue();
        model.BundleTitleText = product.GetLocalized(x => x.BundleTitleText);
        model.BundlePerItemPricing = product.BundlePerItemPricing;
        model.BundlePerItemShipping = product.BundlePerItemShipping;
        model.BundlePerItemShoppingCart = product.BundlePerItemShoppingCart;

        var basePricePricingOptions = _priceCalculationService.CreateDefaultOptions(false, customer, currency, ctx.BatchContext);
        basePricePricingOptions.TaxFormat = null;
        model.BasePriceInfo = await _priceCalculationService.GetBasePriceInfoAsync(product, basePricePricingOptions);

        var dimension = await _db.MeasureDimensions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == _measureSettings.BaseDimensionId);
        var weight = await _db.MeasureWeights.AsNoTracking().FirstOrDefaultAsync(x => x.Id == _measureSettings.BaseWeightId);
        var dimensionSystemKeyword = dimension?.SystemKeyword ?? string.Empty;
        var weightSystemKeyword = weight?.SystemKeyword ?? string.Empty;

        model.Weight = new Measure(model.WeightValue, weightSystemKeyword);
        model.Height = new Measure(product.Height, dimensionSystemKeyword);
        model.Length = new Measure(product.Length, dimensionSystemKeyword);
        model.Width = new Measure(product.Width, dimensionSystemKeyword);
        model.DimensionSystemKeyword = dimensionSystemKeyword;

        if (productBundleItem != null)
        {
            model.ThumbDimensions = _mediaSettings.BundledProductPictureSize;
        }
        else if (ctx.IsAssociatedProduct)
        {
            model.ThumbDimensions = _mediaSettings.AssociatedProductPictureSize;
        }

        // Delivery Time.
        DeliveryTime deliveryTime = null;
        var deliveryPresentation = _catalogSettings.DeliveryTimesInProductDetail;

        model.IsShippingEnabled = product.IsShippingEnabled;
        model.DeliveryTimesPresentation = deliveryPresentation;
        model.DisplayDeliveryTimeAccordingToStock = product.DisplayDeliveryTimeAccordingToStock(_catalogSettings);

        if (model.IsAvailable || model.DisplayDeliveryTimeAccordingToStock)
        {
            deliveryTime = await _deliveryTimeService.GetDeliveryTimeAsync(product, _catalogSettings);
            if (deliveryTime != null)
            {
                model.DeliveryTimeName = deliveryTime.GetLocalized(x => x.Name);
                model.DeliveryTimeHexValue = deliveryTime.ColorHexValue;

                if (deliveryPresentation == DeliveryTimesPresentation.DateOnly || deliveryPresentation == DeliveryTimesPresentation.LabelAndDate)
                {
                    model.DeliveryTimeDate = _deliveryTimeService.GetFormattedDeliveryDate(deliveryTime);
                }
            }
        }

        if (!model.IsAvailable && model.DeliveryTimeName.IsEmpty() && deliveryPresentation != DeliveryTimesPresentation.None)
        {
            model.DeliveryTimeName = T("ShoppingCart.NotAvailable");
        }

        // INFO: Product-level "OfferShippingDetails" (schema.org) should only be emitted when the shipping rule can be determined
        // without any customer-specific context. In this implementation, that is limited to products marked as free shipping.
        if (product.IsFreeShipping
            && product.IsShippingEnabled
            && model.IsAvailable
            && productBundleItem == null
            && !ctx.IsAssociatedProduct
            && _catalogSettings.ShippingMetadataInProductDetail)
        {
            var countryCodes = await _db.Countries
                .Where(x => x.Published && x.AllowsShipping)
                .OrderBy(x => x.DisplayOrder)
                .Select(x => x.TwoLetterIsoCode)
                .ToListAsync();
            if (countryCodes.Count > 0)
            {
                deliveryTime ??= await _deliveryTimeService.GetDeliveryTimeAsync(product, _catalogSettings);

                // INFO: Our delivery time data only contains a total min/max delivery window and does not
                // distinguish between handling time and transit time. To avoid generating an incorrect split,
                // we map the total range to transitTime only and omit handlingTime.
                var minDays = deliveryTime?.MinDays;
                var maxDays = deliveryTime?.MaxDays;
                if (minDays != null && maxDays != null && maxDays < minDays)
                {
                    (maxDays, minDays) = (minDays, maxDays);
                }

                model.ShippingDetails.Add(new()
                {
                    ShippingCosts = 0,
                    CurrencyCode = currency.CurrencyCode,
                    CountryCodes = countryCodes,
                    TransitMinDays = minDays,
                    TransitMaxDays = maxDays
                });
            }
        }

        var quantityUnit = await _db.QuantityUnits.GetQuantityUnitByIdAsync(product.QuantityUnitId ?? 0, _catalogSettings.ShowDefaultQuantityUnit);
        if (quantityUnit != null)
        {
            model.QuantityUnitName = quantityUnit.GetLocalized(x => x.Name);
            model.QuantityUnitNamePlural = quantityUnit.GetLocalized(x => x.NamePlural);
        }

        // Back in stock subscriptions.
        if (product.ManageInventoryMethod == ManageInventoryMethod.ManageStock &&
            product.BackorderMode == BackorderMode.NoBackorders &&
            product.AllowBackInStockSubscriptions &&
            product.StockQuantity <= 0)
        {
            // Out of stock.
            model.DisplayBackInStockSubscription = true;
            model.BackInStockAlreadySubscribed = await _stockSubscriptionService.IsSubscribedAsync(product, customer, store.Id);
        }
    }

    protected async Task PrepareProductCartModelAsync(ProductDetailsModel model, ProductDetailsModelContext ctx, int selectedQuantity)
    {
        using var chronometer = _services.Chronometer.Step("PrepareProductCartModel");

        var toCart = model.AddToCart;
        var product = ctx.Product;

        toCart.ProductId = product.Id;
        toCart.AvailableForPreOrder = product.AvailableForPreOrder;
        toCart.HideQuantityControl = product.HideQuantityControl;
        toCart.CollapsibleAssociatedProduct = ctx.IsAssociatedProduct && (ctx.GroupedProductConfiguration?.Collapsible ?? _catalogSettings.CollapsibleAssociatedProducts);

        await product.MapQuantityInputAsync(toCart, selectedQuantity);
        toCart.QuantityUnitName = model.QuantityUnitName; // TODO: (mc) remove 'QuantityUnitName' from parent model later
        toCart.QuantityUnitNamePlural = model.QuantityUnitNamePlural; // TODO: (mc) remove 'QuantityUnitName' from parent model later

        // 'add to cart', 'add to wishlist' buttons.
        toCart.DisableBuyButton = !ctx.DisplayPrices || product.DisableBuyButton ||
            !_services.Permissions.Authorize(Permissions.Cart.AccessShoppingCart);

        toCart.DisableWishlistButton = !ctx.DisplayPrices || product.DisableWishlistButton
            || product.ProductType == ProductType.GroupedProduct
            || !_services.Permissions.Authorize(Permissions.Cart.AccessWishlist);

        toCart.CustomerEntersPrice = model.Price.CustomerEntersPrice;
        if (toCart.CustomerEntersPrice)
        {
            var minCustomerEnteredPrice = _currencyService.ConvertFromPrimaryCurrency(product.MinimumCustomerEnteredPrice, ctx.Currency);
            var maxCustomerEnteredPrice = _currencyService.ConvertFromPrimaryCurrency(product.MaximumCustomerEnteredPrice, ctx.Currency);

            toCart.CustomerEnteredPrice = minCustomerEnteredPrice.Amount;
            toCart.CustomerEnteredPriceRange = T("Products.EnterProductPrice.Range",
                _currencyService.ConvertToWorkingCurrency(minCustomerEnteredPrice),
                _currencyService.ConvertToWorkingCurrency(maxCustomerEnteredPrice));
        }

        // Add-to-Cart button summary for screen readers.
        if (!toCart.DisableBuyButton
            && !toCart.AvailableForPreOrder
            && !ctx.IsAssociatedProduct
            && product.ProductType != ProductType.GroupedProduct
            && ctx.ProductBundleItem == null)
        {
            if (product.ProductType == ProductType.SimpleProduct)
            {
                var attributeInfo = ctx.VariantEvaluation?.HasSelection == true
                    ? await _productAttributeFormatter.FormatAttributesAsync(ctx.VariantEvaluation.Selection, product, ProductAttributeFormatOptions.PlainText, ctx.Customer)
                    : string.Empty;

                toCart.AddToCartSummary = T("Aria.Label.CartItemSummaryWithAttributes", model.Name, model.Price.FinalPrice.ToString(), selectedQuantity, attributeInfo);
            }
            else
            {
                // The cart button is not updated after quantity changes, so quantity cannot be included.
                toCart.AddToCartSummary = T("Aria.Label.CartItemSummary", model.Name, model.Price.FinalPrice.ToString());
            }
        }
    }

    protected void PrepareProductGiftCardsModel(ProductDetailsModel model, ProductDetailsModelContext ctx)
    {
        model.GiftCard.IsGiftCard = ctx.Product.IsGiftCard;
        if (model.GiftCard.IsGiftCard)
        {
            model.GiftCard.GiftCardType = ctx.Product.GiftCardType;
            model.GiftCard.SenderName = ctx.Customer.GetFullName();
            model.GiftCard.SenderEmail = ctx.Customer.Email;
        }
    }

    protected async Task PrepareProductTagsModelAsync(ProductDetailsModel model, Product product)
    {
        var storeId = _services.StoreContext.CurrentStore.Id;
        var cacheKey = string.Format(ModelCacheInvalidator.PRODUCTTAG_BY_PRODUCT_MODEL_KEY, product.Id, _services.WorkContext.WorkingLanguage.Id, storeId);

        model.ProductTags = await _services.CacheFactory.GetMemoryCache().GetAsync(cacheKey, async (o) =>
        {
            o.ExpiresIn(TimeSpan.FromHours(3));

            await _db.LoadCollectionAsync(product, x => x.ProductTags);

            var models = new List<ProductTagModel>();
            var productCountsMap = await _productTagService.GetProductCountsMapAsync(null, storeId);

            foreach (var tag in product.ProductTags.Where(x => x.Published))
            {
                if (productCountsMap.TryGetValue(tag.Id, out var productCount) && productCount > 0)
                {
                    models.Add(new ProductTagModel
                    {
                        Id = tag.Id,
                        Name = tag.GetLocalized(x => x.Name),
                        Slug = tag.BuildSlug(),
                        ProductCount = productCount
                    });
                }
            }

            return models.OrderBy(x => x.Name).ToList();
        });
    }

    protected async Task PrepareRelatedProductsModelAsync(ProductDetailsModel model, Product product)
    {
        var relatedProductIds = await _db.RelatedProducts
            .AsNoTracking()
            .ApplyProductId1Filter(product.Id)
            .Select(x => x.ProductId2)
            .ToArrayAsync();

        var products = await _db.Products
            .ApplyAclFilter(_services.WorkContext.CurrentCustomer)
            .ApplyStoreFilter(_services.StoreContext.CurrentStore.Id)
            .Where(x => relatedProductIds.Contains(x.Id))
            .ToListAsync();

        products = products.OrderBySequence(relatedProductIds).ToList();

        var settings = GetBestFitProductSummaryMappingSettings(ProductSummaryViewMode.Grid, x =>
        {
            x.DeliveryTimesPresentation = DeliveryTimesPresentation.None;
        });

        model.RelatedProducts = await MapProductSummaryModelAsync(products, settings);
        model.RelatedProducts.ShowBasePrice = false;
    }

    protected async Task PrepareAlsoPurchasedProductsModelAsync(ProductDetailsModel model, Product product)
    {
        if (!_catalogSettings.ProductsAlsoPurchasedEnabled)
        {
            return;
        }

        var storeId = _services.StoreContext.CurrentStore.Id;

        var alsoPurchasedProductIds = await _services.Cache.GetAsync(string.Format(ModelCacheInvalidator.PRODUCTS_ALSO_PURCHASED_IDS_KEY, product.Id, storeId), async () =>
        {
            return await _db.OrderItems
                .SelectAlsoPurchasedProductIds(product.Id, _catalogSettings.ProductsAlsoPurchasedNumber, storeId)
                .ToArrayAsync();
        });

        var products = await _db.Products
            .ApplyAclFilter(_services.WorkContext.CurrentCustomer)
            .ApplyStoreFilter(storeId)
            .Where(x => alsoPurchasedProductIds.Contains(x.Id))
            .ToListAsync();

        products = products.OrderBySequence(alsoPurchasedProductIds).ToList();

        var settings = GetBestFitProductSummaryMappingSettings(ProductSummaryViewMode.Mini);
        model.AlsoPurchased = await MapProductSummaryModelAsync(products, settings);
    }

    #endregion

    public MediaGalleryModel PrepareProductDetailsMediaGalleryModel(
        ProductDetailsModelContext ctx,
        IList<MediaFileInfo> files,
        string productName,
        ICollection<int> allCombinationImageIds,
        bool isAssociatedProduct,
        ProductVariantAttributeCombination combination = null)
    {
        var model = new MediaGalleryModel
        {
            ModelName = productName,
            DefaultAlt = productName,
            BoxEnabled = true, // TODO: make a setting for this in the future
            ImageZoomEnabled = _mediaSettings.DefaultPictureZoomEnabled,
            ImageZoomType = _mediaSettings.PictureZoomType,
            ThumbSize = _mediaSettings.ProductThumbPictureSizeOnProductDetailsPage,
            ImageSize = _mediaSettings.ProductDetailsPictureSize
        };

        if (isAssociatedProduct)
        {
            model.ImageSize = _mediaSettings.AssociatedProductPictureSize;
            model.ThumbSize = _mediaSettings.AssociatedProductHeaderThumbSize;
        }
        else if (ctx.ProductBundleItem != null)
        {
            model.ThumbSize = _mediaSettings.BundledProductPictureSize;
        }

        MediaFileInfo defaultFile = null;
        var combiAssignedImages = combination?.GetAssignedMediaIds();

        if (files.Count > 0)
        {
            var displayAllImagesNumber = ctx?.Product?.DisplayAllImagesNumber ?? _catalogSettings.DisplayAllImagesNumber;

            if (files.Count <= displayAllImagesNumber)
            {
                // Show all images.
                foreach (var file in files)
                {
                    model.Files.Add(PrepareMediaFileInfo(file, model));

                    if (defaultFile == null && combiAssignedImages != null && combiAssignedImages.Contains(file.Id))
                    {
                        model.GalleryStartIndex = model.Files.Count - 1;
                        defaultFile = file;
                    }
                }
            }
            else
            {
                // Images not belonging to any combination...
                if (allCombinationImageIds != null)
                {
                    foreach (var file in files.Where(p => !allCombinationImageIds.Contains(p.Id)))
                    {
                        model.Files.Add(PrepareMediaFileInfo(file, model));
                    }
                }

                // Plus images belonging to selected combination.
                if (combiAssignedImages != null)
                {
                    foreach (var file in files.Where(p => combiAssignedImages.Contains(p.Id)))
                    {
                        model.Files.Add(PrepareMediaFileInfo(file, model));

                        if (defaultFile == null)
                        {
                            model.GalleryStartIndex = model.Files.Count - 1;
                            defaultFile = file;
                        }
                    }
                }

                if (model.Files.Count == 0)
                {
                    // No combination exists for the selection and all images are assigned to combinations.
                    model.Files.Add(PrepareMediaFileInfo(files[0], model));
                }
            }

            if (defaultFile == null)
            {
                model.GalleryStartIndex = 0;
                defaultFile = files.First();
            }
        }

        if (defaultFile == null && !_catalogSettings.HideProductDefaultPictures)
        {
            if (isAssociatedProduct)
            {
                model.FallbackUrl = _mediaService.GetFallbackUrl(_mediaSettings.AssociatedProductPictureSize);
                model.ThumbFallbackUrl = _mediaService.GetFallbackUrl(_mediaSettings.AssociatedProductHeaderThumbSize);
            }
            else
            {
                model.FallbackUrl = _mediaService.GetFallbackUrl(ctx.ProductBundleItem != null ? _mediaSettings.BundledProductPictureSize : _mediaSettings.ProductDetailsPictureSize);
                model.ThumbFallbackUrl = model.FallbackUrl;
            }
        }

        return model;
    }

    protected async Task<List<ProductSpecificationModel>> PrepareProductSpecificationModelAsync(ProductDetailsModelContext ctx)
    {
        Guard.NotNull(ctx);

        var product = ctx.Product;
        var cacheKey = string.Format(ModelCacheInvalidator.PRODUCT_SPECS_MODEL_KEY, product.Id, _services.WorkContext.WorkingLanguage.Id);

        return await _services.CacheFactory.GetMemoryCache().GetAsync(cacheKey, async () =>
        {
            // INFO: Use navigation properties because data is only required on product detail page.
            // See also CatalogHelper.ProductSummary.MapProductSpecificationModels.
            await _db.LoadCollectionAsync(product, x => x.ProductSpecificationAttributes, false,
                q => q.Include(x => x.SpecificationAttributeOption.SpecificationAttribute.CollectionGroupMapping.CollectionGroup));

            var result =
                (from x in product.ProductSpecificationAttributes
                 let option = x.SpecificationAttributeOption
                 let attr = option.SpecificationAttribute
                 let collGroup = attr.CollectionGroupMapping?.CollectionGroup
                 let isGrouped = collGroup?.Published ?? false
                 where (x.ShowOnProductPage == null && attr.ShowOnProductPage == true) || x.ShowOnProductPage == true
                 orderby x.DisplayOrder, attr.DisplayOrder, attr.Name
                 select new ProductSpecificationModel
                 {
                     IsGrouped = isGrouped,
                     CollectionGroupName = isGrouped ? collGroup.GetLocalized(y => y.Name) : null,
                     CollectionGroupDisplayOrder = isGrouped ? collGroup.DisplayOrder : 0,
                     SpecificationAttributeId = attr.Id,
                     SpecificationAttributeName = attr.GetLocalized(y => y.Name),
                     SpecificationAttributeOption = option.GetLocalized(y => y.Name),
                     Essential = attr.Essential,
                     DisplayOrder = option.DisplayOrder
                 })
                .ToList();

            return result;
        });
    }

    public async Task PrepareProductReviewsModelAsync(ProductReviewsModel model, Product product, int? take = null)
    {
        Guard.NotNull(product);
        Guard.NotNull(model);

        model.ProductId = product.Id;
        model.ProductName = product.GetLocalized(x => x.Name);
        model.ProductSeName = await product.GetActiveSlugAsync();
        model.CanReview = _catalogSettings.AllowAnonymousUsersToReviewProduct || !_services.WorkContext.CurrentCustomer.IsGuest();
        model.DisplayCaptcha = _captchaSettings.IsActiveTarget(CaptchaSettings.Targets.ProductReview);
        model.ShowVerfiedPurchaseBadge = _catalogSettings.ShowVerfiedPurchaseBadge;

        await _db.LoadCollectionAsync(product, x => x.ProductReviews, false, q => q
            .Include(x => x.Customer)
            .ThenInclude(x => x.CustomerRoleMappings)
            .ThenInclude(x => x.CustomerRole));

        model.TotalReviewsCount = product.ProductReviews.Count(x => x.IsApproved);

        var reviews = product.ProductReviews
            .Where(x => x.IsApproved)
            .OrderByDescending(x => x.CreatedOnUtc)
            .Take(take ?? int.MaxValue)
            .ToList();

        if (reviews.Count > 0)
        {
            var unverifiedCustomerIds = reviews
                .Where(x => x.IsVerifiedPurchase == null)
                .ToDistinctArray(x => x.CustomerId);

            var orderCustomerIds = await _db.Orders
                .Where(x => unverifiedCustomerIds.Contains(x.CustomerId) && x.OrderItems.Any(y => y.ProductId == product.Id))
                .Select(x => x.CustomerId)
                .ToArrayAsync();

            foreach (var review in reviews)
            {
                var writtenOn = _services.DateTimeHelper.ConvertToUserTime(review.CreatedOnUtc, DateTimeKind.Utc);

                model.Items.Add(new()
                {
                    Id = review.Id,
                    CustomerId = review.CustomerId,
                    CustomerName = review.Customer.FormatUserName(),
                    AllowViewingProfiles = _customerSettings.AllowViewingProfiles && review.Customer != null && !review.Customer.IsGuest(),
                    Title = review.Title,
                    ReviewText = review.ReviewText,
                    Rating = review.Rating,
                    Helpfulness = new()
                    {
                        ProductReviewId = review.Id,
                        HelpfulYesTotal = review.HelpfulYesTotal,
                        HelpfulNoTotal = review.HelpfulNoTotal,
                    },
                    // Look in order history of customer whether he/she has purchased the product.
                    IsVerifiedPurchase = review.IsVerifiedPurchase ?? orderCustomerIds.Contains(review.CustomerId),
                    WrittenOnStr = writtenOn.ToString("M") + ' ' + writtenOn.ToString("yyyy"),
                    WrittenOn = review.CreatedOnUtc
                });
            }
        }
    }

    public async Task<DeliveryTimeModel> PrepareDeliveryTimeModel(
        Product product,
        ProductSummaryMappingSettings settings,
        bool? isStockManaged = null)
    {
        isStockManaged ??= product.ManageInventoryMethod != ManageInventoryMethod.DontManageStock;

        var presentation = settings.DeliveryTimesPresentation;
        var model = new DeliveryTimeModel
        {
            Id = product.GetDeliveryTimeIdAccordingToStock(_catalogSettings, isStockManaged) ?? 0,
            ShowDeliveryTime = presentation != DeliveryTimesPresentation.None && product.ProductType != ProductType.GroupedProduct && product.IsShippingEnabled,
        };

        if (!model.ShowDeliveryTime)
        {
            return model;
        }

        // INFO: (core) Don't uncomment this part
        //model.StockAvailablity = contextProduct.FormatStockMessage(_localizationService);
        //model.DisplayDeliveryTimeAccordingToStock = contextProduct.DisplayDeliveryTimeAccordingToStock(_catalogSettings);

        //var deliveryTime = _deliveryTimeService.GetDeliveryTime(contextProduct);
        //if (deliveryTime != null)
        //{
        //	model.DeliveryTimeName = deliveryTime.GetLocalized(x => x.Name);
        //	model.DeliveryTimeHexValue = deliveryTime.ColorHexValue;
        //}

        model.DisplayDeliveryTimeAccordingToStock = product.DisplayDeliveryTimeAccordingToStock(_catalogSettings, isStockManaged);

        var deliveryTime = await GetDeliveryTimeAsync(model.Id);
        if (deliveryTime != null)
        {
            model.DeliveryTimeName = deliveryTime.GetLocalized(x => x.Name);
            model.DeliveryTimeHexValue = deliveryTime.ColorHexValue;

            // Due to lack of space, the grid view does not show a date for the delivery time.
            if (settings.ViewMode >= ProductSummaryViewMode.List
                && (presentation == DeliveryTimesPresentation.DateOnly || presentation == DeliveryTimesPresentation.LabelAndDate))
            {
                model.DeliveryTimeDate = _deliveryTimeService.GetFormattedDeliveryDate(deliveryTime);
            }
        }

        if (product.DisplayStockAvailability && isStockManaged.Value)
        {
            if (product.StockQuantity > 0)
            {
                model.StockAvailability = product.DisplayStockQuantity
                    ? T("Products.Availability.InStockWithQuantity", product.StockQuantity)
                    : T("Products.Availability.InStock");
            }
            else
            {
                model.StockAvailability = product.BackorderMode == BackorderMode.NoBackorders || product.BackorderMode == BackorderMode.AllowQtyBelow0
                    ? T("Products.Availability.OutOfStock")
                    : T("Products.Availability.Backordering");
            }
        }

        var label = model.DisplayDeliveryTimeAccordingToStock ? model.DeliveryTimeName : model.StockAvailability;

        if (label.HasValue() && (!model.DeliveryTimeDate.HasValue()
            || presentation == DeliveryTimesPresentation.LabelOnly
            || presentation == DeliveryTimesPresentation.LabelAndDate))
        {
            model.StatusLabel = label;
        }

        if (model.StatusLabel.IsEmpty() && model.DeliveryTimeDate.IsEmpty())
        {
            model.ShowDeliveryTime = false;
        }

        return model;
    }

    private async Task<string> GetLegalInfo(
        Product product,
        Customer customer,
        Store store,
        Money? shippingSurcharge)
    {
        using var psb = StringBuilderPool.Instance.Get(out var sb);
        var legalInfo = _catalogSettings.LegalInfoInProductDetail;

        if (!product.IsTaxExempt && legalInfo.HasFlag(ProductLegalInfo.Tax))
        {
            var taxDisplayType = await _services.WorkContext.GetTaxDisplayTypeAsync(customer, store.Id);
            sb.Append(T(taxDisplayType == TaxDisplayType.IncludingTax ? "Tax.InclVAT" : "Tax.ExclVAT"));

            if (_taxSettings.DisplayTaxRates)
            {
                var taxRate = await _taxService.GetTaxRateAsync(product, customer: customer);
                if (taxRate.Rate != 0)
                {
                    var formattedTaxRate = _taxService.FormatTaxRate(taxRate.Rate);
                    sb.Grow($"({formattedTaxRate}%)");
                }
            }
        }

        var surcharge = shippingSurcharge.GetValueOrDefault() > 0
            ? shippingSurcharge.Value.WithPostFormat("{0}").ToString(true)
            : null;

        if (!product.IsShippingEnabled || product.IsFreeShipping)
        {
            if (legalInfo.HasFlag(ProductLegalInfo.Shipping))
            {
                // Lowercase variant when appended to the tax info.
                sb.Grow(T(sb.Length > 0 ? "Products.FreeShippingInfo" : "Common.FreeShipping"), ", ");
            }
        }
        else if (legalInfo.HasFlag(ProductLegalInfo.Shipping))
        {
            var shippingInfoUrl = await _urlHelper.TopicAsync("ShippingInfo");
            string shippingInfo;

            if (surcharge != null)
            {
                shippingInfo = shippingInfoUrl.HasValue()
                    ? T("Products.ShippingInfoUrlWithSurcharge", shippingInfoUrl, surcharge)
                    : T("Products.ShippingInfoWithSurcharge", surcharge);
            }
            else
            {
                shippingInfo = shippingInfoUrl.HasValue()
                    ? T("Products.ShippingInfoUrl", shippingInfoUrl)
                    : T("Products.ShippingInfo");
            }

            sb.Grow(shippingInfo, ", ");
        }
        else if (surcharge != null)
        {
            // The shipping surcharge affects the price, so always display it, even if the shipping note is turned off.
            sb.Grow(T(sb.Length > 0 ? "Products.ShippingSurchargeInfo" : "Common.AdditionalShippingSurcharge", surcharge), ", ");
        }

        return sb.ToString();
    }

    private MediaFileInfo PrepareMediaFileInfo(MediaFileInfo file, MediaGalleryModel model)
    {
        file.Alt = file.File.GetLocalized(x => x.Alt)?.Value.NullEmpty() ?? model.DefaultAlt;
        file.TitleAttribute = file.File.GetLocalized(x => x.Title)?.Value.NullEmpty() ?? model.ModelName;

        _services.DisplayControl.Announce(file.File);

        // Return for chaining
        return file;
    }

    private static dynamic BuildMapperParams(ProductDetailsModelContext context, int quantity)
    {
        dynamic paramObj = new ExpandoObject();
        paramObj.Context = context;
        paramObj.Quantity = quantity;
        return paramObj;
    }
}
