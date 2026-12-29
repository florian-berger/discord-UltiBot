using Markdig;
using Microsoft.AspNetCore.Components;

namespace DiscordBot.Host.Content;

public sealed class MarkdownRenderer(TextPlaceholders placeholders)
{
    private readonly MarkdownPipeline _pipeline =
        new MarkdownPipelineBuilder().DisableHtml().UsePipeTables().UseAutoIdentifiers().Build();

    public MarkupString Render(string markdown) =>
        new(Markdown.ToHtml(placeholders.Replace(markdown), _pipeline));
}
