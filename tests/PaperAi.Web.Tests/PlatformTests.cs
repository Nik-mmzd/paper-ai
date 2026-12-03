using System.Text;
using PaperAi.Web.Platform;

namespace PaperAi.Web.Tests;

public class PlatformTests
{
    [Fact]
    public void Parses_the_command_line()
    {
        var defaults = WebOptions.Parse([]);
        Assert.Equal(new WebOptions(null, WebOptions.DefaultPort, RunOnce: false, OpenBrowser: true, ShowHelp: false), defaults);

        var all = WebOptions.Parse(["--data", "/srv/paperai", "--PORT", "8080", "--no-browser"]);
        Assert.Equal(new WebOptions("/srv/paperai", 8080, RunOnce: false, OpenBrowser: false, ShowHelp: false), all);

        // A pass from the command line never opens the browser.
        Assert.False(WebOptions.Parse(["--run"]).OpenBrowser);
        Assert.True(WebOptions.Parse(["--help"]).ShowHelp);
    }

    [Theory]
    [InlineData("--port")]
    [InlineData("--port", "0")]
    [InlineData("--port", "70000")]
    [InlineData("--port", "-1")]
    [InlineData("--data")]
    [InlineData("--urls", "http://0.0.0.0:80")]
    public void Refuses_mistakes(params string[] args) =>
        Assert.Throws<FormatException>(() => WebOptions.Parse(args));

    [Fact]
    public void One_copy_per_data_folder()
    {
        using var temp = new TempDirectory();
        var data = temp.Combine("data");

        using (var first = InstanceLock.TryAcquire(data))
        {
            Assert.NotNull(first);
            Assert.Null(InstanceLock.TryAcquire(data));
            Assert.NotNull(InstanceLock.TryAcquire(temp.Combine("other")));
            first.PublishAddress("http://localhost:7317/");
            Assert.Equal("http://localhost:7317/", InstanceLock.ReadAddress(data));
        }

        // Exiting removes the address and frees the folder.
        Assert.Null(InstanceLock.ReadAddress(data));
        using var again = InstanceLock.TryAcquire(data);
        Assert.NotNull(again);
    }

    [Fact]
    public void A_stale_address_is_dropped_by_the_next_copy()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Path);
        File.WriteAllText(temp.Combine(InstanceLock.AddressFileName), "http://localhost:7317/");

        using var instance = InstanceLock.TryAcquire(temp.Path);

        Assert.Null(InstanceLock.ReadAddress(temp.Path));
    }

    [Fact]
    public void Ignores_an_address_that_is_not_local_http()
    {
        using var temp = new TempDirectory();
        File.WriteAllText(temp.Combine(InstanceLock.AddressFileName), "file:///etc/passwd");

        Assert.Null(InstanceLock.ReadAddress(temp.Path));
    }

    [Fact]
    public void Adds_the_link_target_before_the_end_of_the_head_and_keeps_the_bytes()
    {
        var page = Encoding.GetEncoding("utf-8").GetBytes("<html><HEAD><meta charset=\"utf-8\"><title>Выпуск</title></HEAD><body>ё</body></html>");

        var result = Encoding.UTF8.GetString(RenderFolder.WithLinkTarget(page));

        Assert.Equal("<html><HEAD><meta charset=\"utf-8\"><title>Выпуск</title><base target=\"_blank\"></HEAD><body>ё</body></html>", result);
    }

    [Fact]
    public void Leaves_a_page_without_a_head_alone()
    {
        var page = Encoding.UTF8.GetBytes("<p>no head</p>");

        Assert.Same(page, RenderFolder.WithLinkTarget(page));
    }
}
