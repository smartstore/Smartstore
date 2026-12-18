using System.Linq;
using Microsoft.AspNetCore.Http;
using Moq;
using NUnit.Framework;
using Smartstore.Core.Catalog.Attributes.Modelling;
using Smartstore.Core.Catalog.Search.Modelling;
using Smartstore.Core.Localization;

namespace Smartstore.Core.Tests.Catalog.Attributes;

[TestFixture]
public class ProductVariantQueryFactoryTests
{
    [Test]
    public void Can_parse_value_alias_with_numeric_variant_key()
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.QueryString = new QueryString("?pvari1751-0-42-2328=g-900-g-4303");

        var workContext = new Mock<IWorkContext>();
        workContext.Setup(x => x.WorkingLanguage).Returns(new Language { Id = 1 });

        var factory = new ProductVariantQueryFactory(
            new HttpContextAccessor { HttpContext = httpContext },
            workContext.Object,
            Mock.Of<ICatalogSearchQueryAliasMapper>());

        var query = factory.CreateFromQuery();
        var variant = query.Variants.Single();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(variant.Value, Is.EqualTo("4303"));
            Assert.That(variant.ValueAlias, Is.EqualTo("g-900-g"));
        }
    }
}
