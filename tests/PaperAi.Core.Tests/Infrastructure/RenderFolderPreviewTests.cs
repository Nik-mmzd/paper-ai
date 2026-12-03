using PaperAi.Core.Paths;
using PaperAi.Core.Platform;

namespace PaperAi.Core.Tests.Infrastructure;

public class RenderFolderPreviewTests
{
    [Fact]
    public void Maps_a_rendered_file_to_the_base_address_with_its_version()
    {
        using var temp = new TempDirectory();
        var paths = new PortableAppPaths(temp.Path, temp.Combine("data"), temp.Combine("out"));
        var file = Path.Combine(paths.RenderDirectory, "newspaper", "issue 7.html");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "<html></html>");

        var url = new RenderFolderPreview(paths, "render/").GetPreviewUrl(file);

        Assert.Equal($"render/newspaper/issue%207.html?v={File.GetLastWriteTimeUtc(file).Ticks}", url);
        Assert.StartsWith("https://render.paperai.local/newspaper/", new RenderFolderPreview(paths, "https://render.paperai.local/").GetPreviewUrl(file));
    }

    [Fact]
    public void Refuses_files_outside_the_render_folder()
    {
        using var temp = new TempDirectory();
        var paths = new PortableAppPaths(temp.Path, temp.Combine("data"), temp.Combine("out"));
        var preview = new RenderFolderPreview(paths, "render/");

        Assert.Null(preview.GetPreviewUrl(paths.SettingsFile));
        Assert.Null(preview.GetPreviewUrl(Path.Combine(paths.RenderDirectory, "..", "settings.json")));
        // A sibling folder whose name starts with the same letters.
        Assert.Null(preview.GetPreviewUrl(paths.RenderDirectory + "-old" + Path.DirectorySeparatorChar + "issue.html"));
    }
}
