using Smartstore.Core.DataExchange;

namespace Smartstore.Web.Api.Controllers;

/// <summary>
/// The endpoint for operations on SyncMapping entity.
/// </summary>
[WebApiGroup(WebApiGroupNames.Platform)]
public class SyncMappingsController : WebApiController<SyncMapping>
{
    [HttpGet("SyncMappings"), ApiQueryable]
    [Permission(Permissions.Configuration.Import.Read)]
    public IQueryable<SyncMapping> Get()
    {
        return Entities.AsNoTracking();
    }

    [HttpGet("SyncMappings({key})"), ApiQueryable]
    [Permission(Permissions.Configuration.Import.Read)]
    public SingleResult<SyncMapping> Get(int key)
    {
        return GetById(key);
    }

    [HttpPost]
    [Permission(Permissions.Configuration.Import.Create)]
    public Task<IActionResult> Post([FromBody] SyncMapping model)
    {
        return PostAsync(model);
    }

    [HttpPut]
    [Permission(Permissions.Configuration.Import.Update)]
    public Task<IActionResult> Put(int key, Delta<SyncMapping> model)
    {
        return PutAsync(key, model);
    }

    [HttpPatch]
    [Permission(Permissions.Configuration.Import.Update)]
    public Task<IActionResult> Patch(int key, Delta<SyncMapping> model)
    {
        return PatchAsync(key, model);
    }

    [HttpDelete]
    [Permission(Permissions.Configuration.Import.Delete)]
    public Task<IActionResult> Delete(int key)
    {
        return DeleteAsync(key);
    }
}