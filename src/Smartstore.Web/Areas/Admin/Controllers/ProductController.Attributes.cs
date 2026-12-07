using Microsoft.AspNetCore.Mvc.Rendering;
using Smartstore.Admin.Models.Catalog;
using Smartstore.Admin.Models.Common;
using Smartstore.ComponentModel;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Core.Catalog.Products;
using Smartstore.Core.Catalog.Rules;
using Smartstore.Core.Checkout.Attributes;
using Smartstore.Core.Content.Media;
using Smartstore.Core.Localization;
using Smartstore.Core.Logging;
using Smartstore.Core.Rules;
using Smartstore.Core.Rules.Filters;
using Smartstore.Core.Security;
using Smartstore.Core.Seo;
using Smartstore.Data;
using Smartstore.Data.Hooks;
using Smartstore.Utilities;
using Smartstore.Web.Models.DataGrid;
using Smartstore.Web.Rendering;

namespace Smartstore.Admin.Controllers;

public partial class ProductController : AdminController
{
    #region Product specification attributes

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductSpecAttrList(GridCommand command, int productId)
    {
        var productSpecAttributes = await _db.ProductSpecificationAttributes
            .AsNoTracking()
            .Include(x => x.SpecificationAttributeOption)
            .ThenInclude(x => x.SpecificationAttribute)
            .ApplyProductsFilter([productId])
            .ThenBy(x => x.SpecificationAttributeOption.SpecificationAttribute.DisplayOrder)
            .ThenBy(x => x.SpecificationAttributeOption.SpecificationAttribute.Name)
            .ApplyGridCommand(command)
            .ToPagedList(command)
            .LoadAsync();

        var rows = productSpecAttributes.Select(x =>
        {
            var attributeId = x.SpecificationAttributeOption.SpecificationAttributeId;
            var psaModel = new ProductSpecificationAttributeModel
            {
                Id = x.Id,
                SpecificationAttributeName = x.SpecificationAttributeOption.SpecificationAttribute.Name,
                SpecificationAttributeOptionName = x.SpecificationAttributeOption.Name,
                SpecificationAttributeId = attributeId,
                SpecificationAttributeOptionId = x.SpecificationAttributeOptionId,
                AllowFiltering = x.AllowFiltering,
                ShowOnProductPage = x.ShowOnProductPage,
                DisplayOrder = x.DisplayOrder,
                Essential = x.SpecificationAttributeOption.SpecificationAttribute.Essential,
                SpecificationAttributeOptionsUrl = Url.Action("GetOptionsByAttributeId", "SpecificationAttribute", new { attributeId })
            };

            return psaModel;
        })
        .ToList();

        return Json(new GridModel<ProductSpecificationAttributeModel>
        {
            Rows = rows,
            Total = await productSpecAttributes.GetTotalCountAsync()
        });
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditAttribute)]
    public async Task<IActionResult> ProductSpecificationAttributeAdd(
        int attributeId,
        int optionId,
        string optionValue,
        bool? allowFiltering,
        bool? showOnProductPage,
        int displayOrder,
        int productId)
    {
        var success = false;
        var message = string.Empty;

        if (attributeId != 0 && optionValue.HasValue())
        {
            try
            {
                if (optionId == 0 && await _db.SpecificationAttributes.AnyAsync(x => x.Id == attributeId))
                {
                    // Handle case where the user enters a new option value multiple times without reloading the edit page.
                    optionId = await _db.SpecificationAttributeOptions
                        .Where(x => x.SpecificationAttributeId == attributeId && x.Name == optionValue)
                        .Select(x => x.Id)
                        .FirstOrDefaultAsync();

                    if (optionId == 0)
                    {
                        var maxDisplayOrder = (await _db.SpecificationAttributeOptions
                            .Where(x => x.SpecificationAttributeId == attributeId)
                            .MaxAsync(x => (int?)x.DisplayOrder)) ?? 0;

                        var newOption = new SpecificationAttributeOption
                        {
                            SpecificationAttributeId = attributeId,
                            Name = optionValue,
                            DisplayOrder = ++maxDisplayOrder
                        };

                        _db.SpecificationAttributeOptions.Add(newOption);
                        await _db.SaveChangesAsync();

                        optionId = newOption.Id;
                    }
                }

                _db.ProductSpecificationAttributes.Add(new()
                {
                    SpecificationAttributeOptionId = optionId,
                    ProductId = productId,
                    AllowFiltering = allowFiltering,
                    ShowOnProductPage = showOnProductPage,
                    DisplayOrder = displayOrder,
                });

                await _db.SaveChangesAsync();
                success = true;
            }
            catch (Exception ex)
            {
                message = ex.Message;
            }
        }
        else
        {
            message = T("Admin.Catalog.Attributes.SpecificationAttributes.PleaseSelect").Value;
        }

        return Json(new { success, message });
    }

    [Permission(Permissions.Catalog.Product.EditAttribute)]
    public async Task<IActionResult> ProductSpecAttrUpdate(ProductSpecificationAttributeModel model)
    {
        var psa = await _db.ProductSpecificationAttributes.FindByIdAsync(model.Id);

        psa.AllowFiltering = model.AllowFiltering;
        psa.ShowOnProductPage = model.ShowOnProductPage;
        psa.DisplayOrder = model.DisplayOrder;
        psa.SpecificationAttributeOptionId = model.SpecificationAttributeOptionId;

        await _db.SaveChangesAsync();

        return Json(new { success = true });
    }

    [Permission(Permissions.Catalog.Product.EditAttribute)]
    public async Task<IActionResult> ProductSpecAttrDelete(GridSelection selection)
    {
        var ids = selection.GetEntityIds();
        var numDeleted = 0;

        if (ids.Any())
        {
            var toDelete = await _db.ProductSpecificationAttributes.GetManyAsync(ids, true);
            _db.ProductSpecificationAttributes.RemoveRange(toDelete);
            await _db.SaveChangesAsync();
            numDeleted = toDelete.Count;
        }

        return Json(new { Success = true, Count = numDeleted });
    }

    #endregion

    #region Product variant attributes

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductVariantAttributeList(GridCommand command, int productId)
    {
        var strRes = new Dictionary<string, string>
        {
            { "EditOptions", T("Admin.Catalog.Products.ProductVariantAttributes.EditOptions") },
            { "EditRules", T("Admin.Catalog.Products.ProductVariantAttributes.EditRules") },
            { "EditOptionsAndRules", T("Admin.Catalog.Products.ProductVariantAttributes.EditOptionsAndRules") },
            { "CopyOptions", T("Admin.Catalog.Products.ProductVariantAttributes.Attributes.Values.CopyOptions") }
        };

        var language = _workContext.WorkingLanguage;
        var attributes = await _db.ProductVariantAttributes
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.ProductVariantAttributeValues)
            .Include(x => x.ProductAttribute)
            .ThenInclude(x => x.ProductAttributeOptionsSets)
            .ApplyProductFilter([productId])
            .ApplyGridCommand(command)
            .ToPagedList(command)
            .LoadAsync();
        var attributeIds = attributes.Select(x => x.Id);

        var provider = _ruleProviderFactory.Value.GetProvider<IAttributeRuleProvider>(RuleScope.ProductAttribute, new AttributeRuleProviderContext(productId));
        var canEditRules = provider is not NullAttributeRuleProvider;

        // INFO: avoid MySQL InvalidOperationException "The LINQ expression '[Microsoft.EntityFrameworkCore.Query.ParameterQueryRootExpression]' could not be translated."
        // in where-clause.
        var rulesCount = (await _db.RuleSets
            .Where(x => x.ProductVariantAttributeId != null && attributeIds.Contains(x.ProductVariantAttributeId.Value))
            .Select(x => new { AttributeId = x.ProductVariantAttributeId.Value, x.Rules.Count })
            .ToListAsync())
            .ToDictionarySafe(x => x.AttributeId, x => x.Count);

        var rows = attributes
            .Select(x =>
            {
                var model = CreateProductVariantAttributeModel(x, true);
                model.NumberOfRules = rulesCount.Get(x.Id);

                if (x.IsListTypeAttribute())
                {
                    model.NumberOfOptions = x.ProductVariantAttributeValues?.Count ?? 0;
                    model.EditLinkText = canEditRules
                        ? strRes["EditOptionsAndRules"].FormatInvariant(model.NumberOfOptions.ToString("N0"), model.NumberOfRules.ToString("N0"))
                        : strRes["EditOptions"].FormatInvariant(model.NumberOfOptions.ToString("N0"));

                    if (x.ProductAttribute.ProductAttributeOptionsSets.Count > 0)
                    {
                        model.OptionSets.Add(new { Id = string.Empty, Name = strRes["CopyOptions"] });

                        x.ProductAttribute.ProductAttributeOptionsSets.Each(set =>
                        {
                            model.OptionSets.Add(new { set.Id, set.Name });
                        });
                    }
                }
                else if (canEditRules)
                {
                    model.EditLinkText = strRes["EditRules"].FormatInvariant(model.NumberOfRules.ToString("N0"));
                }

                return model;
            })
            .ToList();

        return Json(new GridModel<ProductModel.ProductVariantAttributeModel>
        {
            Rows = rows,
            Total = await attributes.GetTotalCountAsync()
        });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductVariantAttributeInsert(ProductModel.ProductVariantAttributeModel model, int productId)
    {
        var pva = new ProductVariantAttribute
        {
            ProductId = productId,
            ProductAttributeId = model.ProductAttributeId,
            TextPrompt = model.TextPrompt,
            CustomData = model.CustomData,
            IsRequired = model.IsRequired,
            AttributeControlTypeId = model.AttributeControlTypeId,
            DisplayOrder = model.DisplayOrder
        };

        try
        {
            _db.ProductVariantAttributes.Add(pva);
            await _db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            Services.Notifier.Error(ex.Message);
            return Json(new { success = false });
        }

        return Json(new { success = true });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductVariantAttributeUpdate(ProductModel.ProductVariantAttributeModel model)
    {
        var pva = await _db.ProductVariantAttributes.FindByIdAsync(model.Id);

        pva.ProductAttributeId = model.ProductAttributeId;
        pva.TextPrompt = model.TextPrompt;
        pva.CustomData = model.CustomData;
        pva.IsRequired = model.IsRequired;
        pva.AttributeControlTypeId = model.AttributeControlTypeId;
        pva.DisplayOrder = model.DisplayOrder;

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            NotifyError(ex.Message);
            return Json(new { success = false });
        }

        return Json(new { success = true });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductVariantAttributeDelete(GridSelection selection)
    {
        var ids = selection.GetEntityIds();
        var numDeleted = 0;

        if (ids.Any())
        {
            var toDelete = await _db.ProductVariantAttributes.GetManyAsync(ids, true);
            _db.ProductVariantAttributes.RemoveRange(toDelete);
            await _db.SaveChangesAsync();
            numDeleted = toDelete.Count;
        }

        return Json(new { Success = true, Count = numDeleted });
    }

    // AJAX.
    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> CopyAttributeOptions(int productVariantAttributeId, int optionsSetId, bool deleteExistingValues)
    {
        var pva = await _db.ProductVariantAttributes
            .Include(x => x.ProductVariantAttributeValues)
            .FindByIdAsync(productVariantAttributeId, false);

        if (pva != null)
        {
            try
            {
                var numberOfCopiedOptions = await _productAttributeService.Value.CopyAttributeOptionsAsync(pva, optionsSetId, deleteExistingValues);

                NotifySuccess(T("Admin.Catalog.Products.ProductVariantAttributes.Attributes.Values.NumberOfCopiedOptions", numberOfCopiedOptions));
            }
            catch (Exception ex)
            {
                NotifyError(ex.Message);
                Logger.Error(ex);
            }
        }
        else
        {
            NotifyError(T("Products.Variants.NotFound", productVariantAttributeId));
        }

        return Json(string.Empty);
    }

    /// <summary>
    /// Deletes old product and checkout attribute file uploads.
    /// </summary>
    /// <param name="days">The number of days to determine which downloads are considered old.</param>
    /// <param name="batchSize">The maximum number of records to process in each batch operation.</param>
    [MaintenanceAction]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> DeleteAttributeFileUploads(int days = 180, int batchSize = 128)
    {
        const int maxBatches = 10000;
        var numTracksDeleted = 0;
        var numDownloadsDeleted = 0;
        var numFilesDeleted = 0;

        try
        {
            using var scope = new DbContextScope(_db, autoDetectChanges: false, minHookImportance: HookImportance.Important);

            var olderThan = DateTime.UtcNow.AddDays(-Math.Abs(days));

            // Go for IDs rather than entities to avoid DbUpdateConcurrencyException.
            var query = _db.Downloads
                .Where(x => x.MediaFileId != null
                    && (x.EntityName == "ProductAttribute" || x.EntityName == "CheckoutAttribute")
                    && x.UpdatedOnUtc < olderThan
                    && x.MediaFile != null
                    && x.MediaFile.Tracks.Count() <= 1)
                .OrderBy(x => x.Id)
                .Select(x => new
                {
                    x.Id,
                    x.MediaFileId,
                    MediaTrackId = x.MediaFile.Tracks.Select(t => (int?)t.Id).FirstOrDefault()
                })
                .Take(batchSize);

            for (var i = 0; i < maxBatches; i++)
            {
                var ids = await query.ToListAsync();
                if (ids.Count == 0)
                {
                    break;
                }

                // First, we need to delete the tracks in order to delete the files.
                var trackIds = ids
                    .Select(x => x.MediaTrackId ?? 0)
                    .Where(x => x != 0)
                    .Distinct()
                    .ToArray();
                if (trackIds.Length > 0)
                {
                    numTracksDeleted += await _db.MediaTracks
                        .Where(x => trackIds.Contains(x.Id))
                        .ExecuteDeleteAsync();
                }

                // Delete downloads.
                var downloadIds = ids.ToDistinctArray(x => x.Id);
                if (downloadIds.Length > 0)
                {
                    numDownloadsDeleted += await _db.Downloads
                        .Where(x => downloadIds.Contains(x.Id))
                        .ExecuteDeleteAsync();
                }

                // Delete files.
                var fileIds = ids
                    .Select(x => x.MediaFileId ?? 0)
                    .Where(x => x != 0)
                    .Distinct()
                    .ToArray();
                if (fileIds.Length > 0)
                {
                    var files = await _db.MediaFiles
                        .Where(x => fileIds.Contains(x.Id))
                        .ToListAsync();
                    foreach (var file in files)
                    {
                        await _mediaService.DeleteFileAsync(file, true);
                    }

                    await _db.SaveChangesAsync();
                    numFilesDeleted += files.Count;
                }
            }

            // Finally, delete orphaned tracks of downloads where the download does not exist anymore.
            // This enables the administrator to delete associated files in the Media Manager.
            numTracksDeleted = await _db.MediaTracks
               .Where(x => x.EntityName == "Download" && x.Property == "MediaFileId" && !_db.Downloads.Any(d => d.Id == x.EntityId))
               .ExecuteDeleteAsync();

            if (numFilesDeleted > 1000 && _db.DataProvider.CanOptimizeTable)
            {
                await CommonHelper.TryAction(() => _db.DataProvider.OptimizeTableAsync<MediaFile>());
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex);
            return Content($"ERROR: {ex.Message}");
        }

        return Content(T("Admin.System.Maintenance.AttributeFileUploadsDeleted",
            numFilesDeleted.ToString("N0"),
            numDownloadsDeleted.ToString("N0"),
            numTracksDeleted.ToString("N0")));
    }

    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductAttributeSwatchEditPopup(string btnId, string formId, int id)
    {
        var pva = await _db.ProductVariantAttributes
            .Include(x => x.ProductAttribute)
            .FindByIdAsync(id, false);
        if (pva == null)
        {
            return NotFound();
        }

        var model = CreateProductVariantAttributeModel(pva, false);

        PrepareSwatchPopupViewBag(btnId, formId, pva);

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductAttributeSwatchEditPopup(string btnId, string formId, ProductModel.ProductVariantAttributeModel model)
    {
        var pva = await _db.ProductVariantAttributes
            .Include(x => x.ProductAttribute)
            .FindByIdAsync(model.Id);
        if (pva == null)
        {
            return NotFound();
        }

        if (ModelState.IsValid)
        {
            pva.SwatchSize = model.SwatchSize != null && Enum.IsDefined(typeof(SwatchSize), model.SwatchSize)
                ? (SwatchSize)model.SwatchSize
                : null;
            pva.SwatchAspectRatio = model.SwatchAspectRatio;
            pva.SwatchShape = model.SwatchShape;
            pva.ShowValueNameInSwatch = model.ShowValueNameInSwatch;
            pva.SwatchPriceDisplay = model.SwatchPriceDisplay;

            try
            {
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View(model);
            }

            ViewBag.RefreshPage = true;
            ViewBag.formId = formId;
            ViewBag.btnId = btnId;
        }
        else
        {
            PrepareSwatchPopupViewBag(btnId, formId, pva);
        }

        return View(model);
    }

    private ProductModel.ProductVariantAttributeModel CreateProductVariantAttributeModel(ProductVariantAttribute pva, bool forList)
    {
        var localization = Services.Localization;
        var language = _workContext.WorkingLanguage;

        var model = new ProductModel.ProductVariantAttributeModel
        {
            Id = pva.Id,
            ProductId = pva.ProductId,
            ProductAttribute = pva.ProductAttribute.GetLocalized(y => y.Name, language, true, false),
            ProductAttributeId = pva.ProductAttributeId,
            TextPrompt = pva.TextPrompt,
            CustomData = pva.CustomData,
            IsRequired = pva.IsRequired,
            AttributeControlTypeStr = localization.GetLocalizedEnum(pva.AttributeControlType, language.Id),
            AttributeControlTypeId = pva.AttributeControlTypeId,
            DisplayOrder = pva.DisplayOrder,
            SwatchSize = pva.SwatchSize != null ? (int?)pva.SwatchSize : null,
            SwatchAspectRatio = pva.SwatchAspectRatio,
            SwatchShape = pva.SwatchShape,
            ShowValueNameInSwatch = pva.ShowValueNameInSwatch,
            SwatchPriceDisplay = pva.SwatchPriceDisplay,
            HasSwatchOverrides = pva.HasSwatchOverrides,
            EditUrl = Url.Action(nameof(EditAttributeValues), new { productVariantAttributeId = pva.Id })
        };

        if (forList && model.HasSwatchOverrides)
        {
            const string resKey = "Admin.Catalog.Attributes.ProductAttributes.Fields.";
            var overrides = new List<string>(5);

            if (pva.SwatchSize is { } size)
            {
                overrides.Add(localization.GetLocalizedEnum(size, language.Id));
            }

            if (pva.SwatchAspectRatio is { } ratio)
            {
                ratio = Math.Round(ratio, 2, MidpointRounding.AwayFromZero);
                var ratioText = ratio switch
                {
                    0.5m => "2:1",
                    0.56m => "16:9",
                    0.67m => "3:2",
                    0.75m => "4:3",
                    1m => "1:1",
                    1.33m => "3:4",
                    1.5m => "2:3",
                    1.78m => "9:16",
                    2m => "1:2",
                    3m => "1:3",
                    < 1m => (1m / ratio).ToStringInvariant("0.##") + ":1",
                    _ => "1:" + ratio.ToStringInvariant("0.##")
                };                

                overrides.Add(ratioText);
            }

            if (pva.SwatchShape is { } shape)
            {
                overrides.Add(localization.GetLocalizedEnum(shape, language.Id));
            }

            if (pva.ShowValueNameInSwatch is { } showName)
            {
                overrides.Add($"{T(resKey + nameof(pva.ShowValueNameInSwatch))}: {T(showName ? "Common.Yes" : "Common.No")}");
            }

            if (pva.SwatchPriceDisplay is { } priceDisplay)
            {
                overrides.Add($"{T(resKey + nameof(pva.SwatchPriceDisplay))}: {localization.GetLocalizedEnum(priceDisplay, language.Id)}");
            }

            model.SwatchOverridesInfo = T("Admin.Common.Overwritten", string.Join(", ", overrides));
        }

        return model;
    }

    private void PrepareSwatchPopupViewBag(string btnId, string formId, ProductVariantAttribute pva)
    {
        var localization = Services.Localization;
        var attribute = pva.ProductAttribute;

        ViewData[nameof(ProductAttributeModel.SwatchSize) + "DefaultValue"] = (int)(attribute.SwatchSize ?? _catalogSettings.DefaultSwatchSize);
        ViewData[nameof(ProductAttributeModel.SwatchSize) + "RangeTicks"] = Enum.GetValues<SwatchSize>()
            .Select(x => localization.GetLocalizedEnum(x))
            .ToList();

        ViewData[nameof(ProductAttributeModel.SwatchAspectRatio) + "DefaultValue"] = attribute.SwatchAspectRatio;

        ViewData[nameof(ProductAttributeModel.SwatchShape) + "DefaultValue"] = attribute.SwatchShape ?? _catalogSettings.DefaultSwatchShape;

        ViewBag.DefaultPriceDisplayMode = localization.GetLocalizedEnum(pva.SwatchPriceDisplay ?? attribute.SwatchPriceDisplay);

        ViewBag.formId = formId;
        ViewBag.btnId = btnId;
    }

    #endregion

    #region Product variant attribute values

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductAttributeValueList(int productVariantAttributeId, GridCommand command)
    {
        var values = await _db.ProductVariantAttributeValues
            .AsNoTracking()
            .ApplyProductAttributeFilter(productVariantAttributeId)
            .ApplyGridCommand(command)
            .ToPagedList(command)
            .LoadAsync();

        var linkedProductIds = values
            .Where(x => x.ValueType == ProductVariantAttributeValueType.ProductLinkage && x.LinkedProductId != 0)
            .ToDistinctArray(x => x.LinkedProductId);

        var linkedProducts = linkedProductIds.Any()
            ? await _db.Products.AsNoTracking().Where(x => linkedProductIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id)
            : new Dictionary<int, Product>();

        var rows = values.Select(x =>
        {
            var model = new ProductModel.ProductVariantAttributeValueModel
            {
                Id = x.Id,
                ProductVariantAttributeId = x.ProductVariantAttributeId,
                Name = x.Name,
                NameString = (x.Color.IsEmpty() ? x.Name : $"{x.Name} - {x.Color}").HtmlEncode(),
                Alias = x.Alias,
                Colors = ColorPaletteModel.Create(x.Color, x.AdditionalColors),
                PictureId = x.MediaFileId,
                PriceAdjustment = x.PriceAdjustment,
                PriceAdjustmentString = x.ValueType == ProductVariantAttributeValueType.Simple ? x.PriceAdjustment.ToString("G29") : string.Empty,
                WeightAdjustment = x.WeightAdjustment,
                WeightAdjustmentString = x.ValueType == ProductVariantAttributeValueType.Simple ? x.WeightAdjustment.ToString("G29") : string.Empty,
                ShippingAdjustment = x.ShippingAdjustment,
                ShippingAdjustmentString = x.ValueType == ProductVariantAttributeValueType.Simple ? x.ShippingAdjustment.ToString("G29") : string.Empty,
                IsPreSelected = x.IsPreSelected,
                DisplayOrder = x.DisplayOrder,
                ValueTypeId = x.ValueTypeId,
                TypeName = Services.Localization.GetLocalizedEnum(x.ValueType),
                TypeNameIcon = x.ValueType == ProductVariantAttributeValueType.ProductLinkage ? "link" : null,
                LinkedProductId = x.LinkedProductId,
                Quantity = x.Quantity
            };

            if (x.ValueType == ProductVariantAttributeValueType.ProductLinkage && linkedProducts.TryGetValue(x.LinkedProductId, out var linkedProduct))
            {
                model.LinkedProductName = linkedProduct.GetLocalized(p => p.Name);
                model.LinkedProductTypeName = linkedProduct.GetProductTypeLabel(Services.Localization);
                model.LinkedProductTypeLabelHint = linkedProduct.ProductTypeLabelHint;
                model.LinkedProductEditUrl = Url.Action(nameof(Edit), new { id = linkedProduct.Id });

                if (model.Quantity > 1)
                {
                    model.QuantityInfo = $" × {model.Quantity}";
                }
            }

            return model;
        })
        .ToList();

        return Json(new GridModel<ProductModel.ProductVariantAttributeValueModel>
        {
            Rows = rows,
            Total = await values.GetTotalCountAsync()
        });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> EditAttributeValues(int productVariantAttributeId)
    {
        var pva = await LoadAttributeSafe(productVariantAttributeId);
        if (pva == null)
        {
            return NotFound();
        }

        var language = _workContext.WorkingLanguage;
        var product = await _db.Products
            .Select(x => new { x.Id, x.Name })
            .FirstOrDefaultAsync(x => x.Id == pva.ProductId);

        var model = new EditProductAttributeModel
        {
            Id = pva.Id,
            ProductName = product?.Name?.EmptyNull(),
            ProductId = pva.ProductId,
            ProductAttributeName = pva.ProductAttribute.GetLocalized(x => x.Name, language, true, false),
            IsListTypeAttribute = pva.IsListTypeAttribute()
        };

        var attributes = await _db.ProductVariantAttributes
            .AsNoTracking()
            .Include(x => x.ProductAttribute)
            .Where(x => x.ProductId == pva.ProductId)
            .Select(x => new
            {
                Pva = x,
                NumberOfOptions = x.ProductVariantAttributeValues.Count,
                NumberOfRules = x.RuleSet != null ? x.RuleSet.Rules.Count : 0
            })
            .OrderBy(x => x.Pva.DisplayOrder)
            .ToListAsync();

        ViewBag.ProductVariantAttributes = attributes
            .Select(x => new ExtendedSelectListItem
            {
                Text = x.Pva.ProductAttribute.GetLocalized(y => y.Name, language, true, false),
                Value = x.Pva.Id.ToString(),
                Disabled = x.Pva.Id == productVariantAttributeId,
                Selected = x.Pva.Id == productVariantAttributeId
            })
            .ToList();

        return View(model);
    }

    private async Task<ProductVariantAttribute> LoadAttributeSafe(int id)
    {
        for (var i = 0; i < 2; ++i)
        {
            try
            {
                return await _db.ProductVariantAttributes
                    .Include(x => x.ProductAttribute)
                    .Include(x => x.RuleSet)
                    .ThenInclude(x => x.Rules)
                    .FindByIdAsync(id, false);
            }
            catch (InvalidOperationException)
            {
                var ruleSetIdsToDelete = await _db.RuleSets
                    .Where(x => x.ProductVariantAttributeId == id)
                    .Select(x => x.Id)
                    .OrderBy(x => x)
                    .Skip(1)
                    .ToArrayAsync();

                if (ruleSetIdsToDelete.Length > 0)
                {
                    await _db.RuleSets
                        .Where(x => ruleSetIdsToDelete.Contains(x.Id))
                        .ExecuteDeleteAsync();
                }
            }
        }

        return null;
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductAttributeValueCreatePopup(string btnId, string formId, int productVariantAttributeId)
    {
        var pva = await _db.ProductVariantAttributes.FindByIdAsync(productVariantAttributeId, false);
        if (pva == null)
        {
            return NotFound();
        }

        var maxDisplayOrder = (await _db.ProductVariantAttributeValues
            .Where(x => x.ProductVariantAttribute.ProductId == pva.ProductId && x.ProductVariantAttribute.ProductAttributeId == pva.ProductAttributeId)
            .MaxAsync(x => (int?)x.DisplayOrder)) ?? 0;

        var model = new ProductModel.ProductVariantAttributeValueModel
        {
            ProductId = pva.ProductId,
            ProductVariantAttributeId = productVariantAttributeId,
            IsListTypeAttribute = pva.IsListTypeAttribute(),
            Quantity = 1,
            DisplayOrder = ++maxDisplayOrder
        };

        AddLocales(model.Locales);

        ViewBag.btnId = btnId;
        ViewBag.formId = formId;
        await PrepareAttributeValueViewBag();

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductAttributeValueCreatePopup(string btnId, string formId, ProductModel.ProductVariantAttributeValueModel model)
    {
        var pva = await _db.ProductVariantAttributes.FindByIdAsync(model.ProductVariantAttributeId);
        if (pva == null)
        {
            return RedirectToAction(nameof(List));
        }

        if (model.ValueTypeId == (int)ProductVariantAttributeValueType.ProductLinkage && await IsBundleItem(pva.ProductId))
        {
            var product = await _db.Products.FindByIdAsync(pva.ProductId, false);
            var productName = product?.Name.NaIfEmpty();

            ModelState.AddModelError(string.Empty, T("Admin.Catalog.Products.BundleItems.NoProductLinkageForBundleItem", productName));
        }

        if (ModelState.IsValid)
        {
            var pvav = await MapperFactory.MapAsync<ProductModel.ProductVariantAttributeValueModel, ProductVariantAttributeValue>(model);
            pvav.MediaFileId = model.PictureId;
            pvav.LinkedProductId = pvav.ValueType == ProductVariantAttributeValueType.Simple ? 0 : model.LinkedProductId;
            pvav.Color = model.Colors?.Color.NullEmpty();
            pvav.AdditionalColors = model.Colors?.GetAdditionalColors();

            try
            {
                _db.ProductVariantAttributeValues.Add(pvav);
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View(model);
            }

            await CommonHelper.TryAction(() => UpdateLocales(pvav, model));

            ViewBag.RefreshPage = true;
            ViewBag.btnId = btnId;
            ViewBag.formId = formId;

            return View(model);
        }

        await PrepareAttributeValueViewBag();

        return View(model);
    }

    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductAttributeValueEditPopup(string btnId, string formId, int id)
    {
        var pvav = await _db.ProductVariantAttributeValues
            .Include(x => x.ProductVariantAttribute)
            .FindByIdAsync(id, false);

        if (pvav == null)
        {
            return RedirectToAction(nameof(List));
        }

        var linkedProduct = await _db.Products.FindByIdAsync(pvav.LinkedProductId, false);

        var model = new ProductModel.ProductVariantAttributeValueModel
        {
            ProductId = pvav.ProductVariantAttribute.ProductId,
            ProductVariantAttributeId = pvav.ProductVariantAttributeId,
            Name = pvav.Name,
            Alias = pvav.Alias,
            Colors = ColorPaletteModel.Create(pvav.Color, pvav.AdditionalColors),
            PictureId = pvav.MediaFileId,
            IsListTypeAttribute = pvav.ProductVariantAttribute.IsListTypeAttribute(),
            PriceAdjustment = pvav.PriceAdjustment,
            WeightAdjustment = pvav.WeightAdjustment,
            ShippingAdjustment = pvav.ShippingAdjustment,
            IsPreSelected = pvav.IsPreSelected,
            DisplayOrder = pvav.DisplayOrder,
            ValueTypeId = pvav.ValueTypeId,
            TypeName = Services.Localization.GetLocalizedEnum(pvav.ValueType),
            TypeNameIcon = pvav.ValueType == ProductVariantAttributeValueType.ProductLinkage ? "link" : null,
            LinkedProductId = pvav.LinkedProductId,
            Quantity = pvav.Quantity
        };

        if (linkedProduct != null)
        {
            model.LinkedProductName = linkedProduct.GetLocalized(p => p.Name);
            model.LinkedProductTypeName = linkedProduct.GetProductTypeLabel(Services.Localization);
            model.LinkedProductTypeLabelHint = linkedProduct.ProductTypeLabelHint;
            model.LinkedProductEditUrl = Url.Action(nameof(Edit), new { id = linkedProduct.Id });

            if (model.Quantity > 1)
            {
                model.QuantityInfo = $" × {model.Quantity}";
            }
        }

        AddLocales(model.Locales, (locale, languageId) =>
        {
            locale.Name = pvav.GetLocalized(x => x.Name, languageId, false, false);
            locale.Alias = pvav.GetLocalized(x => x.Alias, languageId, false, false);
        });

        ViewBag.btnId = btnId;
        ViewBag.formId = formId;
        await PrepareAttributeValueViewBag();

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductAttributeValueEditPopup(string btnId, string formId, ProductModel.ProductVariantAttributeValueModel model)
    {
        var pvav = await _db.ProductVariantAttributeValues
            .Include(x => x.ProductVariantAttribute)
            .FindByIdAsync(model.Id);

        if (pvav == null)
        {
            return RedirectToAction(nameof(List));
        }

        if (model.ValueTypeId == (int)ProductVariantAttributeValueType.ProductLinkage && await IsBundleItem(pvav.ProductVariantAttribute.ProductId))
        {
            var product = await _db.Products.FindByIdAsync(pvav.ProductVariantAttribute.ProductId, false);
            var productName = product?.Name.NaIfEmpty();

            ModelState.AddModelError(string.Empty, T("Admin.Catalog.Products.BundleItems.NoProductLinkageForBundleItem", productName));
        }

        if (ModelState.IsValid)
        {
            await MapperFactory.MapAsync(model, pvav);
            pvav.MediaFileId = model.PictureId;
            pvav.LinkedProductId = pvav.ValueType == ProductVariantAttributeValueType.Simple ? 0 : model.LinkedProductId;
            pvav.Color = model.Colors?.Color.NullEmpty();
            pvav.AdditionalColors = model.Colors?.GetAdditionalColors();

            try
            {
                await UpdateLocales(pvav, model);
                await _db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ModelState.AddModelError(string.Empty, ex.Message);
                return View(model);
            }

            ViewBag.RefreshPage = true;
            ViewBag.btnId = btnId;
            ViewBag.formId = formId;
        }

        await PrepareAttributeValueViewBag();

        return View(model);
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductAttributeValueDelete(GridSelection selection)
    {
        var ids = selection.GetEntityIds();
        var numDeleted = 0;

        if (ids.Any())
        {
            var toDelete = await _db.ProductVariantAttributeValues.GetManyAsync(ids, true);
            _db.ProductVariantAttributeValues.RemoveRange(toDelete);
            await _db.SaveChangesAsync();
            numDeleted = toDelete.Count;
        }

        return Json(new { Success = true, Count = numDeleted });
    }

    private async Task UpdateLocales(ProductVariantAttributeValue pvav, ProductModel.ProductVariantAttributeValueModel model)
    {
        foreach (var localized in model.Locales)
        {
            await _localizedEntityService.ApplyLocalizedValueAsync(pvav, x => x.Name, localized.Name, localized.LanguageId);
            await _localizedEntityService.ApplyLocalizedValueAsync(pvav, x => x.Alias, localized.Alias, localized.LanguageId);
        }
    }

    private Task<bool> IsBundleItem(int productId)
    {
        if (productId == 0)
        {
            return Task.FromResult(false);
        }

        var query =
            from pbi in _db.ProductBundleItem.AsNoTracking()
            join bundle in _db.Products.AsNoTracking() on pbi.BundleProductId equals bundle.Id
            where pbi.ProductId == productId && !bundle.Deleted
            select pbi;

        return query.AnyAsync();
    }

    private async Task PrepareAttributeValueViewBag()
    {
        var weight = await _db.MeasureWeights
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == _measureSettings.BaseWeightId);

        ViewBag.BaseWeightKeyword = weight?.SystemKeyword ?? string.Empty;
        ViewBag.PrimaryCurrencyCode = _currencyService.PrimaryCurrency.CurrencyCode;
    }

    #endregion

    #region Product variant attribute combinations

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> ProductVariantAttributeCombinationList(GridCommand command, int productId)
    {
        var customer = _workContext.CurrentCustomer;
        var product = await _db.Products.FindByIdAsync(productId, false);
        var productSlug = await product.GetActiveSlugAsync();
        var index = Math.Max((command.Page - 1) * command.PageSize, 0);

        var allCombinations = await _db.ProductVariantAttributeCombinations
            .AsNoTracking()
            .Where(x => x.ProductId == product.Id)
            .OrderBy(x => x.Id)
            .ApplyGridCommand(command)
            .ToPagedList(command)
            .LoadAsync();

        await _productAttributeMaterializer.Value.PrefetchProductVariantAttributesAsync(allCombinations.Select(x => x.AttributeSelection));

        var mapper = MapperFactory.GetMapper<ProductVariantAttributeCombination, ProductVariantAttributeCombinationModel>();
        var rows = await allCombinations.SelectAwait(async x =>
        {
            var pvacModel = await mapper.MapAsync(x);
            pvacModel.ProductId = product.Id;
            pvacModel.ProductUrl = await _productUrlHelper.Value.GetProductPathAsync(product.Id, productSlug, x.AttributeSelection);
            pvacModel.EntityIndex = index++;
            pvacModel.AttributesXml = await _productAttributeFormatter.Value.FormatAttributesAsync(
                x.AttributeSelection,
                product,
                new ProductAttributeFormatOptions { HtmlEncode = false, IncludeHyperlinks = false },
                customer);

            return pvacModel;
        })
        .ToListAsync();

        return Json(new GridModel<ProductVariantAttributeCombinationModel>
        {
            Rows = rows,
            Total = await allCombinations.GetTotalCountAsync()
        });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> ProductVariantAttributeCombinationDelete(GridSelection selection)
    {
        var ids = selection.GetEntityIds();
        var numDeleted = 0;

        if (ids.Any())
        {
            var toDelete = await _db.ProductVariantAttributeCombinations.GetManyAsync(ids, true);
            _db.ProductVariantAttributeCombinations.RemoveRange(toDelete);
            await _db.SaveChangesAsync();
            numDeleted = toDelete.Count;
        }

        return Json(new { Success = true, Count = numDeleted });
    }

    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> AttributeCombinationCreatePopup(string btnId, string formId, int productId)
    {
        var product = await _db.Products.FindByIdAsync(productId, false);
        if (product == null)
        {
            return RedirectToAction(nameof(List));
        }

        var model = new ProductVariantAttributeCombinationModel();
        await PrepareProductAttributeCombinationModel(model, null, product);
        PrepareViewBag(btnId, formId, false, false);

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> AttributeCombinationCreatePopup(
        string btnId,
        string formId,
        int productId,
        ProductVariantAttributeCombinationModel model,
        ProductVariantQuery query)
    {
        var product = await _db.Products
            .Include(x => x.ProductVariantAttributes)
            .ThenInclude(x => x.ProductAttribute)
            .FindByIdAsync(productId);

        if (product == null)
        {
            return NotFound();
        }

        // INFO: IShoppingCartValidator.ValidateProductAttributesAsync is not suitable here because only list type attributes are processed.
        // The admin would not be able to add required non-list types otherwise.
        var warnings = new List<string>();
        var listTypeAttributes = product.ProductVariantAttributes.AsQueryable().ApplyListTypeFilter();
        var (selection, _) = await _productAttributeMaterializer.Value.CreateAttributeSelectionAsync(query, listTypeAttributes, product.Id, 0);

        var foundCombination = await _productAttributeMaterializer.Value.FindAttributeCombinationAsync(product.Id, selection);
        if (foundCombination != null)
        {
            warnings.Add(T("Admin.Catalog.Products.ProductVariantAttributes.AttributeCombinations.CombiExists"));
        }

        if (!selection.HasAttributes)
        {
            warnings.Add(T("Admin.Catalog.Products.ProductVariantAttributes.AttributeCombinations.SelectAttributes"));
        }

        if (warnings.Count == 0)
        {
            var combination = await MapperFactory.MapAsync<ProductVariantAttributeCombinationModel, ProductVariantAttributeCombination>(model);
            combination.RawAttributes = selection.AsJson();
            combination.SetAssignedMediaIds(model.AssignedPictureIds);

            _db.ProductVariantAttributeCombinations.Add(combination);
            await _db.SaveChangesAsync();
        }

        await PrepareProductAttributeCombinationModel(model, null, product);
        PrepareViewBag(btnId, formId, warnings.Count == 0, false);

        if (warnings.Count > 0)
        {
            model.Warnings = warnings;
        }

        return View(model);
    }

    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> AttributeCombinationEditPopup(
        int id,
        string btnId,
        string formId,
        int entityIndex)
    {
        var model = await PrepareProductAttributeCombinationModel(id);
        if (model == null)
        {
            return NotFound();
        }

        model.EntityIndex = entityIndex;

        PrepareViewBag(btnId, formId);

        return View(model);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> AttributeCombinationEditPopup(string btnId, string formId, ProductVariantAttributeCombinationModel model)
    {
        if (ModelState.IsValid)
        {
            if (!await SaveProductVariantAttributeCombination(model))
            {
                return NotFound();
            }
        }

        PrepareViewBag(btnId, formId, true);
        ViewBag.CloseWindow = true;
        ViewBag.PopupId = "attribute-combinations";

        return View(model);
    }

    // AJAX.
    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> EditSiblingAttributeCombination(
        GridCommand command,
        int productId,
        int entityIndex,
        int totalRecords,
        bool next)
    {
        // Update "entityIndex" to index of sibling.
        entityIndex += next ? 1 : -1;
        if (entityIndex < 0)
        {
            entityIndex = totalRecords - 1;
        }
        else if (entityIndex >= totalRecords)
        {
            entityIndex = 0;
        }

        // Same query as in ProductVariantAttributeCombinationList.
        var query = _db.ProductVariantAttributeCombinations
            .Where(x => x.ProductId == productId)
            .OrderBy(x => x.Id)
            .ApplyGridCommand(command, false)
            .Select(x => x.Id);

        if (entityIndex > 0)
        {
            query = query.Skip(entityIndex);
        }

        var siblingId = await query.Take(1).FirstOrDefaultAsync();
        //$"- next:{next} id:{currentId} siblingId:{siblingId} skip:{entityIndex}".Dump();

        ViewBag.IsEdit = true;

        var partial = string.Empty;
        var model = await PrepareProductAttributeCombinationModel(siblingId);
        if (model != null)
        {
            partial = await InvokePartialViewAsync("_CreateOrUpdateAttributeCombinationPopup", model);
        }

        return new JsonResult(new { entityIndex, partial });
    }

    // AJAX.
    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> SaveAttributeCombination(ProductVariantAttributeCombinationModel model)
    {
        var success = false;

        if (ModelState.IsValid)
        {
            success = await SaveProductVariantAttributeCombination(model);
        }
        else
        {
            ModelState.Values
                .SelectMany(x => x.Errors)
                .Select(x => x.ErrorMessage)
                .Take(3)
                .Each(msg => NotifyError(msg));
        }

        return new JsonResult(new { success });
    }

    private async Task<bool> SaveProductVariantAttributeCombination(ProductVariantAttributeCombinationModel model)
    {
        var combination = await _db.ProductVariantAttributeCombinations.FindByIdAsync(model.Id);
        if (combination != null)
        {
            var rawAttributes = combination.RawAttributes;
            await MapperFactory.MapAsync(model, combination);
            combination.RawAttributes = rawAttributes;
            combination.SetAssignedMediaIds(model.AssignedPictureIds);

            await _db.SaveChangesAsync();
            return true;
        }

        return false;
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> CreateAllAttributeCombinations(int productId)
    {
        if (!await _db.Products.AnyAsync(x => x.Id == productId))
        {
            throw new ArgumentException(T("Products.NotFound", productId));
        }

        await _productAttributeService.Value.CreateAllAttributeCombinationsAsync(productId);

        return Json(string.Empty);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.EditVariant)]
    public async Task<IActionResult> DeleteAllAttributeCombinations(int productId)
    {
        if (!await _db.Products.AnyAsync(x => x.Id == productId))
        {
            throw new ArgumentException(T("Products.NotFound", productId));
        }

        var toDelete = await _db.ProductVariantAttributeCombinations
            .AsQueryable()
            .Where(x => x.ProductId == productId)
            .ToListAsync();

        _db.ProductVariantAttributeCombinations.RemoveRange(toDelete);
        await _db.SaveChangesAsync();

        return Json(string.Empty);
    }

    [HttpPost]
    [Permission(Permissions.Catalog.Product.Read)]
    public async Task<IActionResult> CombinationExistenceNote(int productId, ProductVariantQuery query)
    {
        var product = await _db.Products
            .Include(x => x.ProductVariantAttributes)
            .ThenInclude(x => x.ProductAttribute)
            .FindByIdAsync(productId);

        if (product == null)
        {
            return new JsonResult(new { Message = T("Products.NotFound", productId), HasWarning = true });
        }

        var listTypeAttributes = product.ProductVariantAttributes.AsQueryable().ApplyListTypeFilter();
        var (selection, _) = await _productAttributeMaterializer.Value.CreateAttributeSelectionAsync(query, listTypeAttributes, product.Id, 0);
        var foundCombination = await _productAttributeMaterializer.Value.FindAttributeCombinationAsync(product.Id, selection);

        string message = T(foundCombination != null
            ? "Admin.Catalog.Products.ProductVariantAttributes.AttributeCombinations.CombiExists"
            : "Admin.Catalog.Products.Variants.ProductVariantAttributes.AttributeCombinations.CombiNotExists");

        return new JsonResult(new
        {
            Message = message,
            HasWarning = foundCombination != null
        });
    }

    private async Task<ProductVariantAttributeCombinationModel> PrepareProductAttributeCombinationModel(int id)
    {
        var combination = await _db.ProductVariantAttributeCombinations.FindByIdAsync(id, false);
        if (combination != null)
        {
            var product = await _db.Products.FindByIdAsync(combination.ProductId, false);
            if (product != null)
            {
                var model = await MapperFactory.MapAsync<ProductVariantAttributeCombination, ProductVariantAttributeCombinationModel>(combination);
                await PrepareProductAttributeCombinationModel(model, combination, product, true);
                return model;
            }
        }

        return null;
    }

    private async Task PrepareProductAttributeCombinationModel(
        ProductVariantAttributeCombinationModel model,
        ProductVariantAttributeCombination entity,
        Product product,
        bool formatAttributes = false)
    {
        Guard.NotNull(model);
        Guard.NotNull(product);

        var baseWeight = await _db.MeasureWeights.FindByIdAsync(_measureSettings.BaseWeightId, false);
        var baseDimension = await _db.MeasureDimensions.FindByIdAsync(_measureSettings.BaseDimensionId);

        model.ProductId = product.Id;
        model.BaseWeightIn = baseWeight?.GetLocalized(x => x.Name) ?? string.Empty;
        model.BaseDimensionIn = baseDimension?.GetLocalized(x => x.Name) ?? string.Empty;
        model.PrimaryStoreCurrencyCode = _currencyService.PrimaryCurrency.CurrencyCode;

        if (entity != null)
        {
            if (formatAttributes)
            {
                model.AttributesXml = await _productAttributeFormatter.Value.FormatAttributesAsync(
                    entity.AttributeSelection,
                    product,
                    new ProductAttributeFormatOptions { IncludeHyperlinks = false },
                    _workContext.CurrentCustomer);
            }
        }
        else
        {
            // It's a new entity, so initialize it properly.
            model.StockQuantity = 10000;
            model.IsActive = true;
            model.AllowOutOfStockOrders = true;
        }

        // Attributes
        var productVariantAttributes = await _db.ProductVariantAttributes
            .AsNoTracking()
            .Include(x => x.ProductAttribute)
            .Include(x => x.ProductVariantAttributeValues)
            .ApplyListTypeFilter()
            .ApplyProductFilter(new[] { product.Id })
            .ToListAsync();

        foreach (var attribute in productVariantAttributes)
        {
            var pvaModel = new ProductVariantAttributeCombinationModel.ProductVariantAttributeModel
            {
                Id = attribute.Id,
                ProductAttributeId = attribute.ProductAttributeId,
                Name = attribute.ProductAttribute.Name,
                TextPrompt = attribute.TextPrompt,
                IsRequired = attribute.IsRequired,
                AttributeControlType = attribute.AttributeControlType
            };

            foreach (var pvaValue in attribute.ProductVariantAttributeValues)
            {
                pvaModel.Values.Add(new()
                {
                    Id = pvaValue.Id,
                    Name = pvaValue.Name,
                    IsPreSelected = pvaValue.IsPreSelected
                });
            }

            model.ProductVariantAttributes.Add(pvaModel);
        }

        // Pictures.
        var files = await _db.ProductMediaFiles
            .AsNoTracking()
            .Include(x => x.MediaFile)
            .ApplyProductFilter(product.Id)
            .Select(x => x.MediaFile)
            .ToListAsync();

        foreach (var file in files)
        {
            model.AssignablePictures.Add(new()
            {
                Id = file.Id,
                IsAssigned = model.AssignedPictureIds.Contains(file.Id),
                Media = _mediaService.ConvertMediaFile(file)
            });
        }

        var quantityUnits = await _db.QuantityUnits
            .AsNoTracking()
            .OrderBy(x => x.DisplayOrder)
            .ToListAsync();

        ViewBag.QuantityUnits = quantityUnits
            .Select(x => new SelectListItem
            {
                Text = x.Name,
                Value = x.Id.ToString(),
                Selected = entity != null && x.Id == entity.QuantityUnitId.GetValueOrDefault()
            })
            .ToList();
    }

    private void PrepareViewBag(string btnId, string formId, bool refreshPage = false, bool isEdit = true)
    {
        ViewBag.btnId = btnId;
        ViewBag.formId = formId;
        ViewBag.RefreshPage = refreshPage;
        ViewBag.IsEdit = isEdit;
    }

    #endregion
}
