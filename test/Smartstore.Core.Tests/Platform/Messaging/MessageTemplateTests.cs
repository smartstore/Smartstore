using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using DotLiquid;
using DotLiquid.NamingConventions;
using NUnit.Framework;
using Smartstore.Core.Tests.Platform.Installation;
using Smartstore.Utilities.Html;

namespace Smartstore.Core.Tests.Platform.Messaging;

[TestFixture]
public class MessageTemplateTests
{
    [Test]
    public void Can_escape_placeholder_value()
    {
        Template.NamingConvention = new CSharpNamingConvention();
        var template = Template.Parse("<b>{{ SenderName | Escape }}</b>");
        var model = Hash.FromAnonymousObject(new { SenderName = "</b><script>alert(1)</script>" });

        var result = template.Render(model);

        Assert.That(result, Does.Not.Contain("<script>"));
        Assert.That(result, Does.Contain("&lt;script&gt;"));
    }

    [Test]
    public void Can_escape_markup_decoded_by_strip_tags()
    {
        Template.NamingConvention = new CSharpNamingConvention();
        var value = HtmlUtility.StripTags("&lt;img src=x onerror=alert(1)&gt;");
        var template = Template.Parse("{{ Value | Escape }}");

        var result = template.Render(Hash.FromAnonymousObject(new { Value = value }));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(value, Does.StartWith("<img"));
            Assert.That(result, Does.Not.Contain("<img"));
        }
        Assert.That(result, Does.Contain("&lt;img"));
    }

    [TestCase("de", "System.ContactUs.xml")]
    [TestCase("en", "System.ContactUs.xml")]
    [TestCase("de", "Product.AskQuestion.xml")]
    [TestCase("en", "Product.AskQuestion.xml")]
    public void Templates_use_escaping(string culture, string fileName)
    {
        var path = Path.Combine(
            SeedingHarness.RepositoryRoot,
            "src",
            "Smartstore.Web",
            "App_Data",
            "EmailTemplates",
            culture,
            fileName);
        var body = XDocument.Load(path).Root.Element("Body").Value;
        var expressions = new List<string>
        {
            "Message.SenderName",
            "Message.SenderEmail"
        };

        if (fileName == "Product.AskQuestion.xml")
        {
            expressions.Add("Message.SenderPhone");
        }

        foreach (var expression in expressions)
        {
            Assert.That(body, Does.Contain($"{{{{ {expression} | Escape }}}}"));
            Assert.That(body, Does.Not.Contain($"{{{{ {expression} }}}}"));
        }
    }
}
