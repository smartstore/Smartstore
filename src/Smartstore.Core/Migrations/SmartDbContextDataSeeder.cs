using Smartstore.Data.Migrations;

namespace Smartstore.Core.Data.Migrations;

public class SmartDbContextDataSeeder : IDataSeeder<SmartDbContext>
{
    public DataSeederStage Stage => DataSeederStage.Early;
    public bool AbortOnFailure => false;

    public async Task SeedAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
        await context.MigrateLocaleResourcesAsync(MigrateLocaleResources);
        await MigrateSettingsAsync(context, cancelToken);
    }

    public async Task MigrateSettingsAsync(SmartDbContext context, CancellationToken cancelToken = default)
    {
    }

    public void MigrateLocaleResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests", "Contact inquiries", "Kontaktanfragen");
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests.Description",
            "The latest newly recorded contact inquiries with links to their messages.",
            "Die neuesten erfassten Kontaktanfragen mit Verweisen auf die Nachrichten.");
        builder.AddOrUpdate("Admin.Dashboard.ContactRequests.Empty",
            "No contact inquiries available. Only newly recorded inquiries whose emails have not been deleted are shown.",
            "Keine Kontaktanfragen vorhanden. Angezeigt werden nur neu erfasste Anfragen, deren E-Mails noch nicht gelöscht wurden.");

        builder.AddOrUpdate("Account.Avatar.InvalidFileType",
            "The file is not a valid image or the image format is not supported.",
            "Die Datei ist kein gültiges Bild oder das Bildformat wird nicht unterstützt.");
        builder.AddOrUpdate("Common.FileUploader.DeniedFileType",
            "The file cannot be uploaded. For security reasons, SVG, HTML and XML files are not allowed.",
            "Die Datei kann nicht hochgeladen werden. SVG-, HTML- und XML-Dateien sind aus Sicherheitsgründen nicht erlaubt.");
    }
}
