using Moq;
using NUnit.Framework;
using Smartstore.Caching;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Core.Catalog.Search.Modelling;
using Smartstore.Core.Configuration;

namespace Smartstore.Core.Tests.Catalog.Search;

[TestFixture]
public class CatalogSearchQueryAliasMapperTests : ServiceTestBase
{
    [Test]
    public void Can_get_variant_option_alias_by_id()
    {
        var productAttribute = new ProductAttribute
        {
            Name = "Weight",
            Alias = "g"
        };
        var variantAttribute = new ProductVariantAttribute
        {
            ProductId = 17,
            ProductAttribute = productAttribute
        };
        var attributeValue = new ProductVariantAttributeValue
        {
            Name = "100 g",
            Alias = "g-100-g",
            ProductVariantAttribute = variantAttribute
        };

        DbContext.ProductVariantAttributeValues.Add(attributeValue);
        DbContext.SaveChanges();

        var mapper = new CatalogSearchQueryAliasMapper(DbContext, NullCache.Instance, Mock.Of<ISettingService>());

        Assert.That(mapper.GetVariantOptionAliasById(attributeValue.Id, 1), Is.EqualTo("g-100-g"));
    }
}
