using Smartstore.Admin.Models.Common;
using Smartstore.Core.Checkout.Orders;
using Smartstore.Core.Common.Services;
using Smartstore.Core.Content.Topics;
using Smartstore.Core.Identity;
using Smartstore.Core.Security;
using Smartstore.Web.Models.DataGrid;

namespace Smartstore.Admin.Controllers;

public class GenericAttributeController : AdminController
{
    private readonly SmartDbContext _db;
    private readonly IGenericAttributeService _genericAttributeService;

    public GenericAttributeController(SmartDbContext db, IGenericAttributeService genericAttributeService)
    {
        _db = db;
        _genericAttributeService = genericAttributeService;
    }

    [HttpPost]
    public IActionResult GenericAttributesList(GridCommand command, string entityName, int entityId)
    {
        var storeId = Services.StoreContext.CurrentStore.Id;
        ViewBag.StoreId = storeId;

        var totalCount = 0;
        var attributesItems = new List<GenericAttributeModel>();

        if (entityName.HasValue() && entityId > 0)
        {
            var (readPermission, _) = GetPermissionNames(entityName);
            var canAccess = readPermission.HasValue() ? Services.Permissions.Authorize(readPermission) : Services.WorkContext.CurrentCustomer.IsAdmin();

            if (canAccess)
            {
                var allAttributes = _genericAttributeService.GetAttributesForEntity(entityName, entityId).UnderlyingEntities;
                var attributes = allAttributes
                    .AsQueryable()
                    .ApplyProtectionFilter()
                    .Where(x => x.StoreId == storeId || x.StoreId == 0)
                    .ApplyGridCommand(command, true);

                totalCount = allAttributes.Count(x => x.StoreId == storeId || x.StoreId == 0);

                attributesItems = attributes
                    .Select(x => new GenericAttributeModel
                    {
                        Id = x.Id,
                        AttributeEntityId = x.EntityId,
                        EntityName = x.KeyGroup,
                        Key = x.Key,
                        Value = x.Value
                    })
                    .ToList();
            }
        }

        var gridModel = new GridModel<GenericAttributeModel>
        {
            Rows = attributesItems,
            Total = totalCount
        };

        return Json(gridModel);
    }

    [HttpPost]
    public async Task<IActionResult> GenericAttributeInsert(GenericAttributeModel model, string entityName, int entityId)
    {
        model.Key = model.Key.TrimSafe();
        model.Value = model.Value.TrimSafe() ?? string.Empty;

        if (ModelState.IsValid)
        {
            var storeId = Services.StoreContext.CurrentStore.Id;
            var (readPermission, updatePermission) = GetPermissionNames(entityName);

            if (entityId <= 0 
                || entityName.IsEmpty()
                || (entityName.EqualsNoCase(nameof(Customer)) && SystemCustomerAttributeNames.ProtectedKeys.Contains(model.Key, StringComparer.OrdinalIgnoreCase)))
            {
                return Json(new { success = false });
            }

            if (await CanUpdate(updatePermission))
            {
                var attr = await _db.GenericAttributes
                    .Where(x => x.EntityId == entityId && x.KeyGroup == entityName && x.Key == model.Key && x.StoreId == storeId)
                    .FirstOrDefaultAsync();

                if (attr == null)
                {
                    _db.GenericAttributes.Add(new GenericAttribute
                    {
                        StoreId = storeId,
                        KeyGroup = entityName,
                        EntityId = entityId,
                        Key = model.Key,
                        Value = model.Value
                    });
                    await _db.SaveChangesAsync();
                    return Json(new { success = true });
                }
                else
                {
                    NotifyWarning(T("Admin.Common.GenericAttributes.NameAlreadyExists", model.Key));
                    return Json(new { success = false });
                }
            }
            else
            {
                return Json(new { success = false });
            }
        }
        else
        {
            var modelStateErrorMessages = ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage);
            NotifyError(modelStateErrorMessages.FirstOrDefault());
            return Json(new { success = false });
        }
    }

    [HttpPost]
    public async Task<IActionResult> GenericAttributeUpdate(GenericAttributeModel model)
    {
        var entityName = model.EntityName;
        var entityId = model.AttributeEntityId;

        model.Key = model.Key.TrimSafe();
        model.Value = model.Value.TrimSafe();

        if (ModelState.IsValid)
        {
            // The submitted group may differ from the group that owns the attribute.
            var attr = await _db.GenericAttributes.FindByIdAsync(model.Id);
            var storeId = Services.StoreContext.CurrentStore.Id;
            var protectedKeys = SystemCustomerAttributeNames.ProtectedKeys;

            if (attr == null 
                || entityId <= 0 
                || attr.EntityId != entityId 
                || attr.KeyGroup != entityName
                || (attr.KeyGroup.EqualsNoCase(nameof(Customer))
                    && (protectedKeys.Contains(attr.Key, StringComparer.OrdinalIgnoreCase) || protectedKeys.Contains(model.Key, StringComparer.OrdinalIgnoreCase)))
                || (attr.StoreId != 0 && attr.StoreId != storeId))
            {
                return Json(new { success = false });
            }

            var (_, updatePermission) = GetPermissionNames(attr.KeyGroup);
            if (await CanUpdate(updatePermission))
            {
                // If the key changed, ensure it isn't being used by another attribute.
                if (!attr.Key.EqualsNoCase(model.Key))
                {
                    var attributes = _genericAttributeService.GetAttributesForEntity(entityName, entityId).UnderlyingEntities;
                    var attr2 = attributes.FirstOrDefault(x => x.StoreId == attr.StoreId && x.Key.Equals(model.Key, StringComparison.InvariantCultureIgnoreCase));

                    if (attr2 != null && attr2.Id != attr.Id)
                    {
                        NotifyWarning(T("Admin.Common.GenericAttributes.NameAlreadyExists", model.Key));
                        return Json(new { success = false });
                    }
                }

                attr.Key = model.Key;
                attr.Value = model.Value;

                await _db.SaveChangesAsync();

                return Json(new { success = true });
            }
            else
            {
                return Json(new { success = false });
            }
        }
        else
        {
            var modelStateErrorMessages = ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage);
            NotifyError(modelStateErrorMessages.FirstOrDefault());
            return Json(new { success = false });
        }
    }

    [HttpPost]
    public async Task<IActionResult> GenericAttributeDelete(GridSelection selection, string entityName, int entityId)
    {
        var ids = selection.GetEntityIds();
        var numDeleted = 0;

        if (ids.Any())
        {
            var (readPermission, updatePermission) = GetPermissionNames(entityName);

            if (entityId <= 0 || entityName.IsEmpty() || !await CanUpdate(updatePermission))
            {
                return Json(new { Success = false, Count = numDeleted });
            }

            var storeId = Services.StoreContext.CurrentStore.Id;

            numDeleted = await _db.GenericAttributes
                .Where(x => ids.Contains(x.Id) && x.KeyGroup == entityName && x.EntityId == entityId)
                .Where(x => x.StoreId == 0 || x.StoreId == storeId)
                .ApplyProtectionFilter()
                .ExecuteDeleteAsync();
        }

        return Json(new { Success = true, Count = numDeleted });
    }

    private async Task<bool> CanUpdate(string permission)
    {
        if (permission.IsEmpty())
        {
            return Services.WorkContext.CurrentCustomer.IsAdmin();
        }

        if (await Services.Permissions.AuthorizeAsync(permission))
        {
            return true;
        }

        NotifyError(await Services.Permissions.GetUnauthorizedMessageAsync(permission));
        return false;
    }

    private static (string ReadPermission, string UpdatePermission) GetPermissionNames(string entityName)
    {
        if (entityName.EqualsNoCase(nameof(Order)))
        {
            return (Permissions.Order.Read, Permissions.Order.Update);
        }
        else if (entityName.EqualsNoCase(nameof(Topic)))
        {
            return (Permissions.Cms.Topic.Read, Permissions.Cms.Topic.Update);
        }
        else if (entityName.EqualsNoCase(nameof(Customer)))
        {
            return (Permissions.Customer.Read, Permissions.Customer.Update);
        }

        // Modules can define additional groups without a core permission mapping.
        // A missing mapping requires full administrator rights for both reads and writes.
        return (null, null);
    }
}
