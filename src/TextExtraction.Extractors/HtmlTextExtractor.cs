using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using TextExtraction.Core;

namespace TextExtraction.Extractors;

/// <summary>The visible text of an HTML page, parsed with AngleSharp. Nothing is executed or loaded.</summary>
public sealed class HtmlTextExtractor : ITextExtractor
{
    private const int NodesPerCancellationCheck = 512;

    private static readonly HashSet<string> Dropped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "head",
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "caption", "dd", "details", "dialog", "div", "dl", "dt",
        "fieldset", "figcaption", "figure", "footer", "form", "h1", "h2", "h3", "h4", "h5", "h6", "header",
        "hgroup", "hr", "li", "main", "nav", "ol", "option", "p", "pre", "section", "summary", "table", "tr", "ul",
    };

    public string FormatId => "html";

    public IReadOnlyCollection<string> FileExtensions { get; } = [".html", ".htm", ".xhtml"];

    public DetectionMode Detection => DetectionMode.Extension;

    public ValueTask<bool> CanHandleAsync(Stream content, CancellationToken ct) =>
        ValueTask.FromResult(ContentProbe.LooksLikeText(content));

    public async Task<RawExtraction> ExtractAsync(Stream content, ExtractionOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ContentProbe.EnsureCodePages();
        try
        {
            content.Position = 0;

            // The default configuration has no scripting, no CSS engine and no resource loader.
            // The parser takes the encoding from the byte order mark, then the meta charset, then UTF-8.
            using var document = await new HtmlParser().ParseDocumentAsync(content, ct).ConfigureAwait(false);

            var warnings = new List<string>();
            var text = document.Body is { } body ? VisibleText(body, options, warnings, ct) : string.Empty;
            var author = document.Head?.QuerySelectorAll("meta")
                .FirstOrDefault(m => string.Equals(m.GetAttribute("name"), "author", StringComparison.OrdinalIgnoreCase))
                ?.GetAttribute("content");
            var metadata = new DocumentMetadata(
                ExtractorSupport.NullIfBlank(document.Title), ExtractorSupport.NullIfBlank(author), null, null, null);
            return new RawExtraction([new TextSegment(SegmentKind.Document, 1, null, text)], metadata, warnings);
        }
        catch (Exception ex) when (ExtractorSupport.IsParseFailure(ex))
        {
            throw new CorruptFileException(innerException: ex);
        }
    }

    /// <summary>The visible text of an HTML fragment or page that is already decoded, such as the body of an email.</summary>
    internal static string VisibleText(string html, ExtractionOptions options, List<string> warnings, CancellationToken ct)
    {
        using var document = new HtmlParser().ParseDocument(html);
        return document.Body is { } body ? VisibleText(body, options, warnings, ct) : string.Empty;
    }

    /// <summary>Walks the tree without recursion, so deeply nested markup cannot overflow the stack.</summary>
    private static string VisibleText(IHtmlElement body, ExtractionOptions options, List<string> warnings, CancellationToken ct)
    {
        var sb = new StringBuilder();
        var preDepth = 0;
        var visited = 0;
        INode? node = body;

        while (node is not null)
        {
            if (++visited % NodesPerCancellationCheck == 0)
            {
                ct.ThrowIfCancellationRequested();
            }

            if (sb.Length > options.MaxExtractedChars)
            {
                warnings.Add(ExtractorSupport.LimitWarning(options.MaxExtractedChars));
                break;
            }

            if (Enter(node, sb, ref preDepth) && node.FirstChild is { } child)
            {
                node = child;
                continue;
            }

            while (true)
            {
                Leave(node, sb, ref preDepth);
                if (ReferenceEquals(node, body))
                {
                    return sb.ToString();
                }

                if (node.NextSibling is { } sibling)
                {
                    node = sibling;
                    break;
                }

                node = node.Parent!;
            }
        }

        return sb.ToString();
    }

    /// <summary>Emits what a node contributes on the way in. Returns false when its children must be skipped.</summary>
    private static bool Enter(INode node, StringBuilder sb, ref int preDepth)
    {
        if (node is IText text)
        {
            AppendText(sb, text.Data, preserveWhitespace: preDepth > 0);
            return false;
        }

        if (node is not IElement element)
        {
            return false; // comments, processing instructions, doctype
        }

        var name = element.LocalName;
        if (Dropped.Contains(name) || element.HasAttribute("hidden"))
        {
            return false;
        }

        switch (name)
        {
            case "br":
                sb.Append('\n');
                return false;
            case "img":
                if (!string.IsNullOrWhiteSpace(element.GetAttribute("alt")))
                {
                    AppendText(sb, " " + element.GetAttribute("alt") + " ", preserveWhitespace: false);
                }

                return false;
            case "td" or "th":
                if (element.PreviousElementSibling is { LocalName: "td" or "th" })
                {
                    sb.Append('\t');
                }

                return true;
            case "pre":
                EnsureNewLine(sb);
                preDepth++;
                return true;
        }

        if (Blocks.Contains(name))
        {
            EnsureNewLine(sb);
        }

        return true;
    }

    private static void Leave(INode node, StringBuilder sb, ref int preDepth)
    {
        if (node is not IElement element || Dropped.Contains(element.LocalName) || element.HasAttribute("hidden"))
        {
            return;
        }

        if (element.LocalName == "pre")
        {
            preDepth--;
        }

        if (Blocks.Contains(element.LocalName))
        {
            EnsureNewLine(sb);
        }
    }

    private static void EnsureNewLine(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != '\n')
        {
            sb.Append('\n');
        }
    }

    /// <summary>Appends text the way a browser renders it: outside <c>pre</c>, a run of whitespace is one space.</summary>
    private static void AppendText(StringBuilder sb, string data, bool preserveWhitespace)
    {
        if (preserveWhitespace)
        {
            sb.Append(data);
            return;
        }

        foreach (var c in data)
        {
            if (c is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                if (sb.Length > 0 && sb[^1] is not (' ' or '\t' or '\n'))
                {
                    sb.Append(' ');
                }
            }
            else
            {
                sb.Append(c);
            }
        }
    }
}
