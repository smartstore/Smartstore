using Microsoft.AspNetCore.Mvc.Filters;
using Smartstore.Core.Localization;
using Smartstore.Core.Web;
using Smartstore.Web.Models.Catalog;

namespace Smartstore.DevTools.Filters.Samples;

internal class SampleProductDetailActionFilter : IActionFilter
{
    private readonly ILocalizationService _localizationService;
    private readonly IViewDataAccessor _viewDataAccessor;

    public SampleProductDetailActionFilter(ILocalizationService localizationService, IViewDataAccessor viewDataAccessor)
    {
        _localizationService = localizationService;
        _viewDataAccessor = viewDataAccessor;
    }

    public void OnActionExecuting(ActionExecutingContext filterContext)
    {
    }

    public void OnActionExecuted(ActionExecutedContext filterContext)
    {
        if (!filterContext.Result.IsHtmlViewResult())
        {
            // The controller action didn't return a view result 
            // => no need to continue any further
            return;
        }

        var viewData = _viewDataAccessor.ViewData;
        if (viewData == null || viewData.Model is not ProductDetailsModel model)
        {
            // There is no model or the model was not of the expected type 
            // => no need to continue any further
            return;
        }

        // modify some property value
        model.ActionItems["dev"] = new ProductDetailsModel.ActionItemModel
        {
            Key = "dev",
            Title = _localizationService.GetResource("Dev"),
            Tooltip = _localizationService.GetResource("Dev.Hint"),
            CssClass = "action-dev ajax-cart-link",
            Icon = "devtools-server",
            //Href = _urlHelper.Action("MyOwnAction", "MyPlugin", new { id = model.Id })
            Href = "https://www.smartstore.com"
        };
    }
}