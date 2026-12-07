using FluentMigrator;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Data.Migrations;

namespace Smartstore.Core.Data.Migrations;

[MigrationVersion("2026-12-07 12:00:00", "Core: Product attribute shipping adjustment")]
internal class ProductAttributeShippingAdjustment : Migration, ILocaleResourcesProvider, IDataSeeder<SmartDbContext>
{
    public override void Up()
    {
        AddColumn(nameof(ProductVariantAttributeValue), nameof(ProductVariantAttributeValue.ShippingAdjustment));
        AddColumn(nameof(ProductAttributeOption), nameof(ProductAttributeOption.ShippingAdjustment));

        void AddColumn(string tableName, string columnName)
        {
            if (!Schema.Table(tableName).Column(columnName).Exists())
            {
                Create.Column(columnName)
                    .OnTable(tableName)
                    .AsDecimal(18, 4)
                    .NotNullable()
                    .WithDefaultValue(0m);
            }
        }
    }

    public override void Down()
    {
        DeleteColumn(nameof(ProductVariantAttributeValue), nameof(ProductVariantAttributeValue.ShippingAdjustment));
        DeleteColumn(nameof(ProductAttributeOption), nameof(ProductAttributeOption.ShippingAdjustment));

        void DeleteColumn(string tableName, string columnName)
        {
            if (Schema.Table(tableName).Column(columnName).Exists())
            {
                Delete.Column(columnName).FromTable(tableName);
            }
        }
    }

    public DataSeederStage Stage => DataSeederStage.Early;
    public bool AbortOnFailure => false;

    public async Task SeedAsync(SmartDbContext context, CancellationToken cancelToken = default)
        => await context.MigrateLocaleResourcesAsync(MigrateLocaleResources);

    public void MigrateLocaleResources(LocaleResourcesBuilder builder)
    {
        builder.AddOrUpdate(
            "Admin.Catalog.Products.ProductVariantAttributes.Attributes.Values.Fields.ShippingAdjustment",
            "Shipping adjustment",
            "Versandkostenanpassung",
            "The shipping charge adjustment for this option. Positive values increase and negative values reduce the shipping charge. The adjustment is applied per item and multiplied by the quantity selected by the customer.",
            "Die Anpassung der Versandkosten für diese Option. Positive Werte erhöhen und negative Werte reduzieren die Versandkosten. Die Anpassung wird pro Stück berechnet und mit der vom Kunden gewählten Menge multipliziert.");
    }
}
