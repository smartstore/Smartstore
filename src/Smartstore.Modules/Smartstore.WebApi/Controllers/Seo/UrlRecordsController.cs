using Smartstore.Core.Seo;

namespace Smartstore.Web.Api.Controllers;

/// <summary>
/// The endpoint for operations on UrlRecord entity.
/// </summary>
[WebApiGroup(WebApiGroupNames.Platform)]
public class UrlRecordsController : WebApiController<UrlRecord>
{
    [HttpGet("UrlRecords"), ApiQueryable]
    [Permission(Permissions.System.UrlRecord.Read)]
    public IQueryable<UrlRecord> Get()
    {
        return Entities.AsNoTracking();
    }

    [HttpGet("UrlRecords({key})"), ApiQueryable]
    [Permission(Permissions.System.UrlRecord.Read)]
    public SingleResult<UrlRecord> Get(int key)
    {
        return GetById(key);
    }

    [HttpPost, ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Post()
    {
        return Forbidden();
    }

    [HttpPut, ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Put()
    {
        return Forbidden();
    }

    [HttpPatch, ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Patch()
    {
        return Forbidden();
    }

    [HttpDelete, ApiExplorerSettings(IgnoreApi = true)]
    public IActionResult Delete()
    {
        return Forbidden();
    }
}