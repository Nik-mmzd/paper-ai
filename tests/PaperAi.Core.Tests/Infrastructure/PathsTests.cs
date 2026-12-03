using PaperAi.Core.Paths;

namespace PaperAi.Core.Tests.Infrastructure;

public class PathsTests
{
    [Fact]
    public void Uses_data_folder_next_to_executable_when_writable()
    {
        using var temp = new TempDirectory();

        var paths = PortableAppPaths.Resolve(temp.Path);

        Assert.Equal(Path.Combine(temp.Path, "data"), paths.DataDirectory);
        Assert.Equal(Path.Combine(temp.Path, "data", "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(temp.Path, "templates"), paths.BundledTemplatesDirectory);
        Assert.Equal(Path.Combine(temp.Path, "data", "templates"), paths.UserTemplatesDirectory);
    }

    [Fact]
    public void Falls_back_to_application_data_when_not_writable()
    {
        using var temp = new TempDirectory();

        var paths = PortableAppPaths.Resolve(temp.Path, isWritable: _ => false);

        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            PortableAppPaths.FallbackFolderName);
        Assert.Equal(expected, paths.DataDirectory);
    }

    [Fact]
    public void Explicit_override_wins()
    {
        using var temp = new TempDirectory();
        var custom = temp.Combine("custom");

        var paths = PortableAppPaths.Resolve(temp.Path, custom, isWritable: _ => false);

        Assert.Equal(custom, paths.DataDirectory);
    }
}
