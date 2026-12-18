using System;
using Moq;
using NUnit.Framework;
using Smartstore.Core.Catalog.Attributes;
using Smartstore.Core.Catalog.Products;
using Smartstore.Core.Catalog.Search.Modelling;
using Smartstore.Core.Localization;

namespace Smartstore.Core.Tests.Catalog.Products;

[TestFixture]
public class ProductUrlHelperTests : ServiceTestBase
{
    [TestCase(null, "?pvari1751-0-42-2328=g-900-g-4303")]
    [TestCase("design", "?design-1751-0-2328=g-900-g-4303")]
    public void Can_create_variant_query(string attributeAlias, string expected)
    {
        var helper = CreateProductUrlHelper(attributeAlias);
        var query = CreateVariantQuery(attributeAlias, "g-900-g");

        var result = helper.ToQueryString(query);

        Assert.That(result, Is.EqualTo(expected));
    }

    private static ProductUrlHelper CreateProductUrlHelper(string attributeAlias)
    {
        var workContext = new Mock<IWorkContext>();
        workContext.Setup(x => x.WorkingLanguage).Returns(new Language { Id = 1 });

        var aliasMapper = new Mock<ICatalogSearchQueryAliasMapper>();
        aliasMapper.Setup(x => x.GetVariantAliasById(42, 1)).Returns(attributeAlias);

        return new ProductUrlHelper(
            null,
            workContext.Object,
            null,
            null,
            null,
            null,
            new Lazy<ICatalogSearchQueryAliasMapper>(() => aliasMapper.Object));
    }

    private static ProductVariantQuery CreateVariantQuery(string attributeAlias, string valueAlias)
    {
        var query = new ProductVariantQuery();
        query.AddVariant(new()
        {
            ProductId = 1751,
            BundleItemId = 0,
            AttributeId = 42,
            VariantAttributeId = 2328,
            Value = "4303",
            Alias = attributeAlias,
            ValueAlias = valueAlias
        });

        return query;
    }
}
