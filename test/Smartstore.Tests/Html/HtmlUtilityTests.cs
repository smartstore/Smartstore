#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using NUnit.Framework;
using Smartstore.Utilities.Html;

namespace Smartstore.Tests.Html;

[TestFixture]
public class HtmlUtilityTests
{
    [Test]
    public void SanitizeHtml_preserves_restricted_comment_profile()
    {
        const string html = "<b style=\"color:red\" class=\"admin\" onclick=\"alert(1)\">text</b><img src=\"/image.png\"><script>alert(1)</script>";

        Assert.That(HtmlUtility.SanitizeHtml(html, HtmlSanitizerOptions.UserCommentSuitable), Is.EqualTo("<b>text</b>"));
    }

    [Test]
    public void SanitizeHtml_preserves_default_css_and_url_restrictions()
    {
        const string html = "<p style=\"color:red;font-size:16px\"><a href=\"https://example.com\">link</a><img src=\"/img.png\"></p>";

        Assert.That(HtmlUtility.SanitizeHtml(html), Is.EqualTo("<p><a>link</a><img src=\"/img.png\"></p>"));
    }

    [TestCase("https://example.com", true)]
    [TestCase("http://example.com", true)]
    [TestCase("/topic", true)]
    [TestCase("javascript:alert(1)", false)]
    [TestCase("JaVaScRiPt:alert(1)", false)]
    [TestCase("java&#x73;cript:alert(1)", false)]
    [TestCase("data:text/html,test", false)]
    public void SanitizeHtml_checks_link_schemes_when_explicitly_allowed(string href, bool allowed)
    {
        var options = new HtmlSanitizerOptions
        {
            AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "class", "href", "rel" },
            AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "http", "https" }
        };
        var html = $"<a href=\"{href}\" rel=\"nofollow\">link</a>";
        var expected = allowed ? html : "<a rel=\"nofollow\">link</a>";

        Assert.That(HtmlUtility.SanitizeHtml(html, options), Is.EqualTo(expected));
    }

    [Test]
    public void SanitizeHtml_document_removes_wrapper_event_attributes()
    {
        var html = HtmlUtility.SanitizeHtml("<html onclick=\"alert(1)\"><body onload=\"alert(1)\"><b>text</b></body></html>", false);

        Assert.That(html, Does.Contain("<b>text</b>"));
        Assert.That(html, Does.Not.Contain("onclick").And.Not.Contain("onload"));
    }

    [Test]
    public void RelativizeFontSizes_converts_inline_pixel_sizes()
    {
        var html = HtmlUtility.RelativizeFontSizes("<p style=\"font-size:24px\">text</p>", 16);

        Assert.That(html, Does.Contain("font-size: 1.5em"));
        Assert.That(html, Does.Contain(">text</p>"));
    }

    [TestCase("<template><img src=x onerror=alert(1)></template><b>text</b>")]
    [TestCase("<svg><style>&lt;/style&gt;&lt;img src=x onerror=alert(1)&gt;</style></svg><b>text</b>")]
    public void SanitizeHtml_removes_template_and_foreign_content(string input)
    {
        Assert.That(HtmlUtility.SanitizeHtml(input), Is.EqualTo("<b>text</b>"));
    }

    [Test]
    public void Email_css_inlining_preserves_relative_font_sizes_and_links()
    {
        // Reduced master.liquid/order.liquid structure: table hints, nested product link,
        // inline border/padding, and a rich-text topic processed before CSS inlining.
        var topic = HtmlUtility.RelativizeFontSizes("<p id=\"topic\" style=\"font-size:24px\">Delivery &amp; returns</p>", 16);
        var input = """
            <html><head><style>
            table.w-100 { width: 100%; -premailer-width: 100%; }
            td { vertical-align: top; -premailer-valign: top; color: #333333; }
            a { color: #0066cc; }
            .text-sm { font-size: 14px; }
            </style><style id="ignore">@media (max-width: 600px) { .w-100 { width: 100%; } }</style></head>
            <body><table class="w-100 order-items" cellpadding="10"><tbody><tr>
            <td style="border-top: 1px solid #eceeef; padding-right: 0; line-height: 1.3em" width="70%">
            <a class="order-item-link text-sm" href="/product?x=1&amp;y=2">Oak &amp; steel</a>
            <img src="/media/product.png" alt="Oak &amp; steel"></td><td class="text-sm">2</td>
            </tr></tbody></table>
            """ + topic + "</body></html>";
        using var preMailer = new PreMailer.Net.PreMailer(input, new Uri("https://shop.example/"));
        var inlined = preMailer.MoveCssInline(true, "#ignore").Html;
        using var document = new HtmlParser().ParseDocument(inlined);

        Assert.That(document.QuerySelectorAll("table > tbody > tr > td"), Has.Length.EqualTo(2));
        Assert.That(document.QuerySelector("table")!.GetAttribute("width"), Is.EqualTo("100%"));
        Assert.That(document.QuerySelector("td")!.GetAttribute("valign"), Is.EqualTo("top"));
        Assert.That(document.QuerySelector("td")!.GetAttribute("style"), Does.Contain("padding-right: 0").And.Contain("border-top: 1px solid #eceeef"));
        Assert.That(document.QuerySelector("a")!.GetAttribute("style"), Does.Contain("color: #0066cc").And.Contain("font-size: 14px"));
        Assert.That(document.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("/product?x=1&y=2"));
        Assert.That(document.QuerySelector("a")!.TextContent, Is.EqualTo("Oak & steel"));
        Assert.That(document.QuerySelector("img")!.GetAttribute("src"), Is.EqualTo("/media/product.png"));
        Assert.That(document.QuerySelector("#topic")!.GetAttribute("style"), Does.Contain("font-size: 1.5em"));
        Assert.That(document.QuerySelectorAll("style"), Has.Length.EqualTo(1));
        Assert.That(document.QuerySelector("style")!.Id, Is.EqualTo("ignore"));
    }

    [TestCase(null, "")]
    [TestCase("", "")]
    [TestCase("<p>Oak &amp; steel&nbsp;20</p><p>cm</p>", "Oak & steel\u00a020cm")]
    [TestCase("<!--note--><script>bad()</script><style>.bad{}</style><svg><text>hidden</text></svg><img alt='hidden'><p>Visible</p>", "Visible")]
    [TestCase("<p>First<br>Second</p><ul><li>Third</li></ul>", "FirstSecondThird")]
    [TestCase("<div><b>Unclosed &lt;tag&gt;", "Unclosed <tag>")]
    public void StripTags_preserves_text_for_descriptions_tickets_and_indexing(string? input, string expected)
    {
        Assert.That(HtmlUtility.StripTags(input), Is.EqualTo(expected));
    }

    [TestCase("  <p>Oak &amp;amp; steel</p>  ", "Oak & steel")]
    [TestCase("<p>&lt;b&gt;plain&lt;/b&gt;</p>", "<b>plain</b>")]
    public void RemoveHtml_trims_and_decodes_text_for_titles_and_search(string input, string expected)
    {
        Assert.That(input.RemoveHtml(), Is.EqualTo(expected));
    }

    [Test]
    public void StripTags_handles_encoded_import_and_export_descriptions()
    {
        const string input = "&lt;p&gt;Oak &amp;amp; steel&lt;/p&gt;";
        Assert.That(HtmlUtility.StripTags(HttpUtility.HtmlDecode(input)), Is.EqualTo("Oak & steel"));
    }

    [TestCase("<div><span>&nbsp;</span><br></div>", true)]
    [TestCase("<p>&#160;</p>", true)]
    [TestCase("<p><span>Content</span></p>", false)]
    [TestCase("<table><tr><td></td></tr></table>", false)]
    [TestCase("<iframe src='/video'></iframe>", false)]
    public void IsEmptyHtml_handles_editor_and_localized_content(string input, bool expected)
    {
        Assert.That(HtmlUtility.IsEmptyHtml(input), Is.EqualTo(expected));
    }

    [Test]
    public void IsEmptyHtml_scans_long_markup_completely()
    {
        var emptyMarkup = string.Concat(Enumerable.Repeat("<p class=\"lead\">&nbsp;<br></p>\r\n", 1000));

        Assert.That(HtmlUtility.IsEmptyHtml("<p>" + new string(' ', 501) + "</p>"), Is.True);
        Assert.That(HtmlUtility.IsEmptyHtml(emptyMarkup), Is.True);
        Assert.That(HtmlUtility.IsEmptyHtml(emptyMarkup + "<p>Text</p>"), Is.False);
        Assert.That(HtmlUtility.IsEmptyHtml(emptyMarkup.AsSpan()), Is.True);
    }

    [TestCase("<P CLASS=x><SPAN></SPAN></P>", true)]
    [TestCase("<p style=\"color: red; margin: 0 auto\" data-x='1'></p>", true)]
    [TestCase("<p/><br/><div />", true)]
    [TestCase("<body><p></p></body>", true)]
    [TestCase("<!DOCTYPE html><html><head></head><body></body></html>", true)]
    [TestCase("<!--><!---><!-- a -- b --><!-- c --->", true)]
    [TestCase("<!-- unterminated <p>Text</p>", true)]
    [TestCase("<p", true)]
    [TestCase("</p></br></table></>", true)]
    [TestCase("<?xml version=\"1.0\"?><![CDATA[x]]>", true)]
    [TestCase("&nbsp;&#160;&#xA0;&#xa0;&ensp;&emsp;&thinsp;", true)]
    [TestCase("<p title=a>b</p>", false)]
    [TestCase("<p title=\"a>b\"></p>", false)]
    [TestCase("<", false)]
    [TestCase("</", false)]
    [TestCase("< p>", false)]
    [TestCase("&", false)]
    [TestCase("&#133;", false)]
    [TestCase("&#x200B;", false)]
    [TestCase("&nbspx", false)]
    [TestCase("&NBSP;", false)]
    [TestCase("&amp;nbsp", false)]
    [TestCase("<pre></pre>", false)]
    [TestCase("<hr>", false)]
    [TestCase("<script></script>", false)]
    [TestCase("<style>p{}</style>", false)]
    [TestCase("<d\u0131v></d\u0131v>", false)]
    [TestCase("\u200B", false)]
    public void IsEmptyHtml_handles_markup_edge_cases(string input, bool expected)
    {
        Assert.That(HtmlUtility.IsEmptyHtml(input), Is.EqualTo(expected));
    }

    [Test]
    public void IsEmptyHtml_treats_exactly_dotnet_white_space_characters_as_empty()
    {
        var mismatches = new List<int>();
        for (var i = 0; i <= char.MaxValue; i++)
        {
            var c = (char)i;
            if (HtmlUtility.IsEmptyHtml(c.ToString()) != char.IsWhiteSpace(c))
            {
                mismatches.Add(i);
            }
        }

        Assert.That(mismatches, Is.Empty);
    }

    [Test]
    public void IsEmptyHtml_matches_html_parser_on_generated_markup()
    {
        // Fragments that can be combined in any order. Some differences to the parser-based reference are
        // deliberate and therefore excluded; each errs on the side of content unless noted:
        // - "&amp;nbsp;" is empty everywhere (the reference treats it as empty only as an element's whole text).
        // - Only the white space references editors produce are recognized, not e.g. "&nbsp" or "&#32;".
        // - A ">" inside an attribute value ends the tag.
        // - An unclosed tag other than empty editor markup is content (the parser drops it).
        // - Stray table parts such as a "<td>" outside a table are content (the parser ignores them).
        // - "--!>" does not end a comment, so the comment extends to the next "-->" (errs on the side of empty).
        string[] fragments =
        [
            "<p>", "</p>", "<P>", "<div class='x'>", "</div>", "<span style=\"color:red\">", "</span>", "<br>", "<br/>", "</br>",
            "<html>", "<head>", "</head>", "<body>", "</body>", "<!DOCTYPE html>", "<p ",
            "&nbsp;", "&#160;", "&#xA0;", "&#x85;", "&#133;", "&#0;", "&ensp;", "&ensp", "&emsp;", "&thinsp;",
            "&amp;", "&lt;", "&copy;", "&", "&#", "< ", "</", "</>", "</table>",
            " ", "\t", "\r\n", "\u00A0", "\u2003", "\u200B", "x", "Text",
            "<!-- c -->", "<!-->", "<!---->", "<?xml?>", "<![CDATA[ x ]]>",
            "<img src=x>", "<hr>", "<table></table>", "<script>x()</script>", "<style>.a{}</style>", "<b></b>"
        ];

        var parser = new HtmlParser();
        var random = new Random(4711);
        var builder = new StringBuilder();
        var mismatches = new List<string>();

        for (var i = 0; i < 20000; i++)
        {
            builder.Clear();
            var count = random.Next(1, 9);
            for (var j = 0; j < count; j++)
            {
                builder.Append(fragments[random.Next(fragments.Length)]);
            }

            var html = builder.ToString();
            if (HtmlUtility.IsEmptyHtml(html) != IsEmptyHtmlReference(parser, html))
            {
                mismatches.Add(html);
            }
        }

        Assert.That(mismatches.Distinct().Take(20), Is.Empty);
    }

    /// <summary>
    /// The former parser-based implementation without its length limit, used as the reference for the scanner.
    /// </summary>
    private static bool IsEmptyHtmlReference(HtmlParser parser, string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return true;
        }

        using var doc = parser.ParseDocument(html);

        IElement? body = null;
        foreach (var el in doc.All)
        {
            switch (el.LocalName)
            {
                case "html":
                case "head":
                case "br":
                    continue;
                case "body":
                    body = el;
                    continue;
                case "p":
                case "div":
                case "span":
                    var text = el.Text().Trim();
                    if (text.Length == 0 || text == "&nbsp;")
                    {
                        continue;
                    }

                    return false;
                default:
                    return false;
            }
        }

        for (var node = body?.FirstChild; node != null; node = node.NextSibling)
        {
            if (node is IText textNode && !string.IsNullOrWhiteSpace(textNode.Data))
            {
                return false;
            }
        }

        return true;
    }

    [TestCase("12px", "0.75em")]
    [TestCase("1.25em", "1.25em")]
    [TestCase("120%", "120%")]
    [TestCase("0px", "0px")]
    public void RelativizeFontSizes_preserves_other_styles_and_non_pixel_sizes(string size, string expected)
    {
        var html = HtmlUtility.RelativizeFontSizes($"<p style='font-size:{size};color:red'><b>Text</b></p>", 16);
        if (size == "12px")
        {
            Assert.That(html, Does.Contain($"font-size: {expected}").And.Contain("color: rgba(255, 0, 0, 1)"));
        }
        else
        {
            Assert.That(html, Does.Contain($"font-size:{expected};color:red"));
        }
        Assert.That(html, Does.Contain("<b>Text</b>"));
    }

    [TestCase(false, false, "")]
    [TestCase(true, false, "<b class=\"keep\">Text</b>")]
    [TestCase(true, true, "<b class=\"keep\" data-id=\"7\">Text</b>")]
    public void SanitizeHtml_respects_explicit_tag_class_and_data_attribute_options(bool keepChildren, bool allowData, string expected)
    {
        var options = new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string> { "b" },
            AllowedAttributes = new HashSet<string> { "class" },
            AllowedCssClasses = new HashSet<string> { "keep" },
            KeepChildNodes = keepChildren,
            AllowDataAttributes = allowData
        };
        Assert.That(HtmlUtility.SanitizeHtml("<div><b class='keep drop' data-id='7' title='drop'>Text</b></div>", options), Is.EqualTo(expected));
    }

    [Test]
    public void SanitizeHtml_applies_disallowed_tags_without_mutating_defaults()
    {
        var options = new HtmlSanitizerOptions { DisallowedTags = new HashSet<string> { "img" } };
        Assert.That(HtmlUtility.SanitizeHtml("<img src='/image.png'><b>Text</b>", options), Is.EqualTo("<b>Text</b>"));
        Assert.That(HtmlUtility.SanitizeHtml("<img src='/image.png'>"), Is.EqualTo("<img src=\"/image.png\">"));
    }

    [TestCase(null, true)]
    [TestCase("", true)]
    [TestCase(" \t\r\n", true)]
    [TestCase("&nbsp;", true)]
    [TestCase("<p>&nbsp;</p>", true)]
    [TestCase("<div><br></div>", true)]
    [TestCase("<br><br>", true)]
    [TestCase("&nbsp;<br>&nbsp;", true)]
    [TestCase("&#160;<br/>&#xA0;", true)]
    [TestCase(" <!-- comment --><br>\t", true)]
    [TestCase("Name<br>Street<br>City", false)]
    [TestCase("Text<br>", false)]
    [TestCase("<br>Text", false)]
    [TestCase("<span></span>Text<div><br></div>", false)]
    [TestCase("&nbsp;Text<br>", false)]
    [TestCase("&amp;", false)]
    [TestCase("&lt;", false)]
    [TestCase("&copy;", false)]
    [TestCase("<br>&amp;nbsp;", true)]
    [TestCase("<p>&amp;nbsp;</p>", true)]
    [TestCase("text", false)]
    [TestCase("<p>text</p>", false)]
    [TestCase("<img src=\"image.jpg\">", false)]
    public void IsEmptyHtml_detects_empty_html(string? html, bool expected)
    {
        Assert.That(HtmlUtility.IsEmptyHtml(html), Is.EqualTo(expected));
    }

    [TestCase(null, false)]
    [TestCase("", false)]
    [TestCase("plain text", false)]
    [TestCase("<p>text", false)]
    [TestCase("</p>", false)]
    [TestCase("<p>text</p>", true)]
    [TestCase("<br><p>text</p>", true)]
    [TestCase("<broken <p>text</p>", true)]
    public void IsHtml_detects_opening_and_closing_tags(string? input, bool expected)
    {
        Assert.That(HtmlUtility.IsHtml(input!), Is.EqualTo(expected));
    }
}
