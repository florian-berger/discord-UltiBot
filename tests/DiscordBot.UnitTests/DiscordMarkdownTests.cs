using DiscordBot.Web.Shared;

namespace DiscordBot.UnitTests;

public sealed class DiscordMarkdownTests
{
    [Theory]
    [InlineData("**a** *b* __c__ ~~d~~ ||e||",
        "<p><strong>a</strong> <em>b</em> <u>c</u> <s>d</s> <mark>e</mark></p>")]
    [InlineData("a\nb", "<p>a<br />\nb</p>")]
    [InlineData("a\n---", "<p>a<br />\n---</p>")]
    [InlineData("# a", "<h1>a</h1>")]
    [InlineData("- a", "<ul>\n<li>a</li>\n</ul>")]
    [InlineData("@everyone <@1>", "<p>@everyone &lt;@1&gt;</p>")]
    public void Shows_text_like_Discord(string text, string html) =>
        Assert.Equal(html, DiscordMarkdown.Render(text).Value.Trim());

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<img src=x onerror=alert(1)>")]
    [InlineData("[a](javascript:alert(1))")]
    [InlineData("[a](<javascript:alert(1)>)")]
    [InlineData("[a][b]\n\n[b]: javascript:alert(1)")]
    [InlineData("<javascript:alert(1)>")]
    [InlineData("[a](data:text/html,x)")]
    [InlineData("![a](https://example.com/a.png)")]
    [InlineData("[![a](https://example.com/a.png)](javascript:alert(1))")]
    public void Contains_no_dangerous_content(string text)
    {
        var html = DiscordMarkdown.Render(text).Value;

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("href", html);
    }

    [Theory]
    [InlineData("[a](https://example.com)")]
    [InlineData("https://example.com")]
    public void Links_open_in_a_new_tab(string text)
    {
        var html = DiscordMarkdown.Render(text).Value;

        Assert.Contains("href=\"https://example.com\"", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.Contains("noopener", html);
    }
}
