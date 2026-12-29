using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Parsers;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;

namespace DiscordBot.Web.Shared;

/// <summary>Shows text approximately as Discord does. The text comes from users, so the result contains no HTML of theirs.</summary>
public static class DiscordMarkdown
{
    private static readonly MarkdownPipeline _pipeline = CreatePipeline();

    public static MarkupString Render(string text)
    {
        var document = Markdown.Parse(text, _pipeline);
        foreach (var link in document.Descendants<LinkInline>().ToList())
        {
            // Discord shows no images in the text, and other addresses such as "javascript:" would be dangerous.
            if (link.IsImage || !IsWebAddress(link.Url))
            {
                link.ReplaceBy(new LiteralInline(string.Concat(
                    link.Descendants<LiteralInline>().Select(literal => literal.Content.ToString()))));
                continue;
            }

            link.GetAttributes().AddProperty("target", "_blank");
            link.GetAttributes().AddProperty("rel", "noopener noreferrer nofollow");
        }

        foreach (var link in document.Descendants<AutolinkInline>().Where(link => !IsWebAddress(link.Url)).ToList())
        {
            link.ReplaceBy(new LiteralInline(link.Url));
        }

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        _pipeline.Setup(renderer);
        renderer.ObjectRenderers.FindExact<EmphasisInlineRenderer>()!.GetTag = GetTag;
        renderer.Render(document);
        return new MarkupString(writer.ToString());
    }

    private static MarkdownPipeline CreatePipeline()
    {
        var builder = new MarkdownPipelineBuilder()
            .DisableHtml()
            .UseSoftlineBreakAsHardlineBreak()
            .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
            .UseAutoLinks();
        // Discord does not know these.
        builder.BlockParsers.TryRemove<IndentedCodeBlockParser>();
        builder.BlockParsers.TryRemove<ThematicBreakParser>();
        builder.BlockParsers.Find<ParagraphBlockParser>()!.ParseSetextHeadings = false;
        builder.InlineParsers.Find<EmphasisInlineParser>()!.EmphasisDescriptors.Add(new EmphasisDescriptor('|', 2, 2, true));
        return builder.Build();
    }

    private static string? GetTag(EmphasisInline emphasis) => (emphasis.DelimiterChar, emphasis.DelimiterCount) switch
    {
        ('_', 2) => "u",
        ('~', _) => "s",
        ('|', _) => "mark",
        (_, 2) => "strong",
        _ => "em",
    };

    private static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}
