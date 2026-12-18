using Microsoft.OData;
using Smartstore.Core.Identity;

namespace Smartstore.Web.Api.Controllers;

/// <summary>
/// The endpoint for operations on GenericAttribute entity.
/// </summary>
/// <remarks>
/// Most of the key "Generic Attributes" are assigned to customers. Therefore, permissions are checked at the customer level
/// to ensure that only authorized users have access to these attributes.
/// Attributes containing credentials or internal state (e.g. access keys and tokens) are hidden. They can be neither read nor written.
/// </remarks>
[WebApiGroup(WebApiGroupNames.Common)]
public class GenericAttributesController : WebApiController<GenericAttribute>
{
    private static readonly string[] _forbiddenCustomerAttributes =
    [
        WebApiService.AttributeUserDataKey,
        SystemCustomerAttributeNames.PasswordRecoveryToken,
        SystemCustomerAttributeNames.AccountActivationToken,
        SystemCustomerAttributeNames.SecurityStamp,
        SystemCustomerAttributeNames.ImpersonatedCustomerId
    ];

    [HttpGet("GenericAttributes"), ApiQueryable]
    [Permission(Permissions.Customer.Read)]
    public IQueryable<GenericAttribute> Get()
    {
        return GetAccessibleAttributes();
    }

    [HttpGet("GenericAttributes({key})"), ApiQueryable]
    [Permission(Permissions.Customer.Read)]
    public SingleResult<GenericAttribute> Get(int key)
    {
        return SingleResult.Create(GetAccessibleAttributes().Where(x => x.Id == key));
    }

    [HttpPost]
    [Permission(Permissions.Customer.Create)]
    [ProducesResponseType(Status403Forbidden)]
    public async Task<IActionResult> Post([FromBody] GenericAttribute entity)
    {
        return await PostAsync(entity, async () =>
        {
            CheckCustomerAttributes(entity);
            await Db.SaveChangesAsync();
        });
    }

    [HttpPut]
    [Permission(Permissions.Customer.Update)]
    [ProducesResponseType(Status403Forbidden)]
    public async Task<IActionResult> Put(int key, Delta<GenericAttribute> model)
    {
        if (!await IsAccessibleAsync(key))
        {
            return NotFound(key);
        }

        return await PutAsync(key, model, async (entity) =>
        {
            CheckCustomerAttributes(entity);
            await Db.SaveChangesAsync();
        });
    }

    [HttpPatch]
    [Permission(Permissions.Customer.Update)]
    [ProducesResponseType(Status403Forbidden)]
    public async Task<IActionResult> Patch(int key, Delta<GenericAttribute> model)
    {
        if (!await IsAccessibleAsync(key))
        {
            return NotFound(key);
        }

        return await PatchAsync(key, model, async (entity) =>
        {
            CheckCustomerAttributes(entity);
            await Db.SaveChangesAsync();
        });
    }

    [HttpDelete]
    [Permission(Permissions.Customer.Delete)]
    [ProducesResponseType(Status403Forbidden)]
    public async Task<IActionResult> Delete(int key)
    {
        if (!await IsAccessibleAsync(key))
        {
            return NotFound(key);
        }

        return await DeleteAsync(key, async (entity) =>
        {
            CheckCustomerAttributes(entity);
            await Db.SaveChangesAsync();
        });
    }

    private IQueryable<GenericAttribute> GetAccessibleAttributes()
    {
        return Entities
            .AsNoTracking()
            .Where(x => !(x.KeyGroup == nameof(Customer) && _forbiddenCustomerAttributes.Contains(x.Key)));
    }

    /// <summary>
    /// Checks the stored key. <see cref="CheckCustomerAttributes"/> only sees the key after the changes were applied,
    /// so that a forbidden attribute could be made accessible by renaming it.
    /// </summary>
    private Task<bool> IsAccessibleAsync(int id)
        => GetAccessibleAttributes().AnyAsync(x => x.Id == id);

    private void CheckCustomerAttributes(GenericAttribute entity)
    {
        if (entity != null
            && entity.KeyGroup.EqualsNoCase(nameof(Customer))
            && _forbiddenCustomerAttributes.Contains(entity.Key, StringComparer.OrdinalIgnoreCase))
        {
            throw new ODataErrorException(ODataHelper.CreateError($"It is not allowed to add, modify or delete a generic attribute of key '{entity.Key}'.", Status403Forbidden));
        }
    }
}