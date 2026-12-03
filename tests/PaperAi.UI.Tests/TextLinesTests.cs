using PaperAi.UI.Forms;

namespace PaperAi.UI.Tests;

public class TextLinesTests
{
    [Fact]
    public void Split_drops_blanks_and_repeats()
    {
        Assert.Equal(["Politics", "Science"], TextLines.Split(" Politics \r\n\r\nScience\nPolitics\n"));
    }

    [Fact]
    public void Same_text_ignores_line_endings_and_margins()
    {
        Assert.True(TextLines.SameText("a\r\n b \n", "a\nb"));
        Assert.False(TextLines.SameText("a", "b"));
    }

    [Fact]
    public void Same_lines_compares_lists()
    {
        Assert.True(TextLines.SameLines("x\ny\n", ["x", "y"]));
        Assert.False(TextLines.SameLines("x", ["x", "y"]));
    }
}
