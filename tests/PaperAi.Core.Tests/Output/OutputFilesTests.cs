using PaperAi.Core.Output;
using PaperAi.Core.Paths;
using PaperAi.Core.Settings;
using PaperAi.Core.Tests.Issues;

namespace PaperAi.Core.Tests.Output;

public class OutputFilesTests
{
    [Fact]
    public void Each_edition_has_a_default_folder_of_its_own()
    {
        using var temp = new TempDirectory();
        var paths = new PortableAppPaths(temp.Path, temp.Combine("data"), temp.Combine("out"));
        var edition = new Edition { Id = "e1", Name = "Tech: news?" };

        var folder = OutputFiles.ResolveFolder("", edition, paths);

        Assert.Equal(Path.Combine(paths.DefaultOutputDirectory, "Tech_ news_"), folder);
        Assert.True(Directory.Exists(folder));
        Assert.Equal(temp.Combine("own"), OutputFiles.ResolveFolder(temp.Combine("own"), edition, paths));
        Assert.Equal(Path.Combine(paths.DefaultOutputDirectory, "e1"), OutputFiles.DefaultFolder(new Edition { Id = "e1", Name = "..." }, paths));
        Assert.Equal(Path.Combine(paths.DefaultOutputDirectory, "e1"), OutputFiles.DefaultFolder(new Edition { Id = "e1", Name = "Con" }, paths));
        Assert.Equal(Path.Combine(paths.DefaultOutputDirectory, "COM10"), OutputFiles.DefaultFolder(new Edition { Id = "e1", Name = "COM10" }, paths));
        Assert.Equal("issue-3", OutputFiles.BuildName("lpt1.news", IssueTestKit.LoadSample("en") with { Number = 3 }, 9, new Edition(), TimeProvider.System));
    }

    [Fact]
    public void File_names_know_the_edition_and_the_number_of_the_issue_in_it()
    {
        var issue = IssueTestKit.LoadSample("en") with { PublicationName = "AI Times", Number = 4 };
        var edition = new Edition { Id = "e1", Name = "Evening" };

        var name = OutputFiles.BuildName("{edition} {id} {publication}", issue, 42, edition, TimeProvider.System);

        Assert.Equal("Evening 4 AI Times", name);
        Assert.Equal("issue 42", OutputFiles.BuildName("issue {id}", issue with { Number = null }, 42, edition, TimeProvider.System));
    }
}
