#nullable enable

using System.Buffers;
using System.Text;

namespace Smartstore.Utilities.Html;

public static partial class HtmlUtility
{
    /// <summary>
    /// All characters for which <see cref="char.IsWhiteSpace(char)"/> returns <c>true</c>.
    /// </summary>
    private readonly static SearchValues<char> _whiteSpaceChars = SearchValues.Create(
        "\t\n\v\f\r \u0085\u00A0\u1680\u2000\u2001\u2002\u2003\u2004\u2005\u2006\u2007\u2008\u2009\u200A\u2028\u2029\u202F\u205F\u3000");

    private readonly static SearchValues<char> _tagNameTerminators = SearchValues.Create("\t\n\f\r />");

    /// <summary>
    /// White space character references that editors produce, including the double-encoded "&amp;amp;nbsp;".
    /// </summary>
    private readonly static string[] _whiteSpaceReferences = ["&nbsp;", "&#160;", "&#xA0;", "&#xa0;", "&amp;nbsp;", "&ensp;", "&emsp;", "&thinsp;"];

    /// <summary>
    /// Checks whether HTML renders no visible content.
    /// </summary>
    /// <remarks>
    /// White space, the white space references editors produce (such as <c>&amp;nbsp;</c>), comments, doctypes and the
    /// elements <c>p</c>, <c>div</c>, <c>span</c>, <c>br</c>, <c>html</c>, <c>head</c> and <c>body</c> (with any attributes)
    /// count as empty. Anything else counts as content. The input is scanned forward without allocating,
    /// and the scan stops at the first content. Rare constructs that are not recognized exactly,
    /// such as a "&gt;" inside an attribute value, count as content.
    /// </remarks>
    public static bool IsEmptyHtml(string? html)
        => html is null || IsEmptyHtml(html.AsSpan());

    /// <inheritdoc cref="IsEmptyHtml(string?)"/>
    public static bool IsEmptyHtml(ReadOnlySpan<char> html)
    {
        while (true)
        {
            var start = html.IndexOfAnyExcept(_whiteSpaceChars);
            if (start == -1)
            {
                return true;
            }

            html = html[start..];

            var length = html[0] switch
            {
                '<' => GetEmptyMarkupLength(html),
                '&' => GetWhiteSpaceReferenceLength(html),
                _ => 0
            };

            if (length == 0)
            {
                return false;
            }

            html = html[length..];
        }
    }

    /// <summary>
    /// Gets the length of the markup at the start of <paramref name="html"/> if it renders no content, or 0 if it may.
    /// </summary>
    private static int GetEmptyMarkupLength(ReadOnlySpan<char> html)
    {
        if (html.StartsWith("<!--"))
        {
            // Searching from index 2 also closes the short forms "<!-->" and "<!--->".
            var end = html[2..].IndexOf("-->");
            return end == -1 ? html.Length : end + 5;
        }

        if (html.Length > 1 && char.IsAsciiLetter(html[1]))
        {
            var name = html[1..];
            var nameEnd = name.IndexOfAny(_tagNameTerminators);
            if (nameEnd != -1)
            {
                name = name[..nameEnd];
            }

            if (!IsEmptyMarkupElement(name))
            {
                return 0;
            }
        }
        else if (html.Length < 3 || html[1] is not ('/' or '!' or '?'))
        {
            // A "<" that starts no tag is text.
            return 0;
        }

        // End tags, doctypes and processing instructions never render content.
        // A ">" inside a quoted attribute value ends the tag early and leaves the rest of the value as text,
        // which errs on the side of content.
        var close = html.IndexOf('>');
        return close == -1 ? html.Length : close + 1;
    }

    private static bool IsEmptyMarkupElement(ReadOnlySpan<char> name)
    {
        // The HTML parser lowercases ASCII letters only, so non-ASCII case folding must not apply.
        return Ascii.EqualsIgnoreCase(name, "p")
            || Ascii.EqualsIgnoreCase(name, "br")
            || Ascii.EqualsIgnoreCase(name, "div")
            || Ascii.EqualsIgnoreCase(name, "span")
            || Ascii.EqualsIgnoreCase(name, "html")
            || Ascii.EqualsIgnoreCase(name, "head")
            || Ascii.EqualsIgnoreCase(name, "body");
    }

    private static int GetWhiteSpaceReferenceLength(ReadOnlySpan<char> html)
    {
        foreach (var reference in _whiteSpaceReferences)
        {
            if (html.StartsWith(reference))
            {
                return reference.Length;
            }
        }

        return 0;
    }
}