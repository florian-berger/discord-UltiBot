using DiscordBot.Abstractions.Messaging;

namespace DiscordBot.UnitTests;

public sealed class ForeignTextTests
{
    [Theory]
    [InlineData("C# is *great*", @"C\# is \*great\*")]
    [InlineData("[Click](https://evil.example)", @"\[Click\](https://evil.example)")]
    [InlineData("<@1> @everyone", @"\<@1\> @everyone")]
    [InlineData("See https://example.com/a_b_c now", "See https://example.com/a_b_c now")]
    public void Foreign_text_cannot_contain_formatting(string text, string expected) =>
        Assert.Equal(expected, ForeignText.Escape(text, 256));

    [Fact]
    public void Escaped_texts_stay_within_the_limit()
    {
        var escaped = ForeignText.Escape(new string('*', 256), 256);

        Assert.InRange(escaped.Length, 200, 256);
        Assert.EndsWith(@"\*…", escaped);
    }
}
