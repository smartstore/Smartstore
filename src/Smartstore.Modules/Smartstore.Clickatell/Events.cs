using Smartstore.Clickatell.Services;
using Smartstore.Clickatell.Settings;
using Smartstore.Core.Checkout.Orders.Events;
using Smartstore.Core.Data;
using Smartstore.Core.Localization;
using Smartstore.Engine;
using Smartstore.Events;

namespace Smartstore.Clickatell;

public class Events : IConsumer
{
    public Localizer T { get; set; } = NullLocalizer.Instance;

    public async Task HandleEventAsync(OrderPlacedEvent message,
        ClickatellHttpClient client,
        SmartDbContext db,
        IApplicationContext applicationContext,
        ClickatellSettings clickatellSettings,
        CancellationToken cancelToken)
    {
        if (!clickatellSettings.Enabled)
        {
            return;
        }

        var module = applicationContext.ModuleCatalog.GetModuleByAssembly(typeof(Events).Assembly);

        await client.SendSmsAsync(
            T("Plugins.Sms.Clickatell.OrderPlacedMessage", message.Order.GetOrderNumber()),
            clickatellSettings,
            cancelToken);

        db.OrderNotes.Add(message.Order, T("Plugins.Sms.Clickatell.SmsSentNote"));

        await db.SaveChangesAsync(cancelToken);
    }
}