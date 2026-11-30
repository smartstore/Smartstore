using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using DotLiquid;
using DotLiquid.NamingConventions;
using NUnit.Framework;
using Smartstore.Core.Tests.Platform.Installation;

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
            "Customer.FullName",
            "Customer.EditUrl",
            "Message.SenderName",
            "Message.SenderEmail"
        };

        if (fileName == "Product.AskQuestion.xml")
        {
            expressions.Add("Message.SenderPhone");
            expressions.Add("Message.ProductUrl");
            expressions.Add("Product.Name");
        }

        foreach (var expression in expressions)
        {
            Assert.That(body, Does.Contain($"{{{{ {expression} | Escape }}}}"));
            Assert.That(body, Does.Not.Contain($"{{{{ {expression} }}}}"));
        }
    }
}
