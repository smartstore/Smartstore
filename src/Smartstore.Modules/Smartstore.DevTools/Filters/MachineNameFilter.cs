using Microsoft.AspNetCore.Mvc.Filters;
using Smartstore.Core.Widgets;
using Smartstore.DevTools.Components;

namespace Smartstore.DevTools.Filters;

public class MachineNameFilter : IResultFilter
{
    private readonly IWidgetProvider _widgetProvider;
    private readonly ProfilerSettings _profilerSettings;

    public MachineNameFilter(IWidgetProvider widgetProvider, ProfilerSettings profilerSettings)
    {
        _widgetProvider = widgetProvider;
        _profilerSettings = profilerSettings;
    }

    public void OnResultExecuting(ResultExecutingContext filterContext)
    {
        if (!_profilerSettings.DisplayMachineName)
        {
            return;
        }

        if (!filterContext.HttpContext.Request.IsNonAjaxGet())
        {
            return;
        }

        // should only run on a full view rendering result or HTML ContentResult
        if (!filterContext.Result.IsHtmlViewResult())
        {
            return;
        }

        _widgetProvider.RegisterViewComponent<MachineNameViewComponent>("end");
    }

    public void OnResultExecuted(ResultExecutedContext filterContext)
    {
    }
}