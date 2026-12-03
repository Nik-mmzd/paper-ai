using System.Text.Json;
using PaperAi.Core.Secrets;

namespace PaperAi.Core.Tests.Infrastructure;

public class PlainFileSecretStoreTests
{
    [Fact]
    public async Task Stores_reads_and_removes_secrets()
    {
        using var temp = new TempDirectory();
        var store = new PlainFileSecretStore(temp.Combine("secrets.json"));

        await store.SetAsync("model.cheap.key", "sk-test", TestContext.Current.CancellationToken);
        await store.SetAsync("source.1.token", "t", TestContext.Current.CancellationToken);

        Assert.Equal("sk-test", await new PlainFileSecretStore(temp.Combine("secrets.json")).GetAsync("model.cheap.key", TestContext.Current.CancellationToken));
        await store.SetAsync("model.cheap.key", null, TestContext.Current.CancellationToken);
        Assert.Null(await store.GetAsync("model.cheap.key", TestContext.Current.CancellationToken));
        Assert.Equal("t", await store.GetAsync("source.1.token", TestContext.Current.CancellationToken));
        Assert.Null(await store.GetAsync("missing", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Ignores_and_keeps_values_of_the_windows_store()
    {
        // A data folder used on Windows holds DPAPI values: they are no keys here, and they must survive a write.
        using var temp = new TempDirectory();
        var path = temp.Combine("secrets.json");
        await File.WriteAllTextAsync(path, """{ "model.cheap.key": "AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA" }""", TestContext.Current.CancellationToken);
        var store = new PlainFileSecretStore(path);

        Assert.Null(await store.GetAsync("model.cheap.key", TestContext.Current.CancellationToken));
        await store.SetAsync("other", "value", TestContext.Current.CancellationToken);

        var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken))!;
        Assert.Equal("AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAA", saved["model.cheap.key"]);
        Assert.Equal(PlainFileSecretStore.Prefix + "value", saved["other"]);
    }

    [Fact]
    public async Task A_broken_file_reads_as_empty()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("secrets.json");
        await File.WriteAllTextAsync(path, "{ not json", TestContext.Current.CancellationToken);

        Assert.Null(await new PlainFileSecretStore(path).GetAsync("any", TestContext.Current.CancellationToken));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task Only_the_owner_may_read_the_file()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix file modes");
        using var temp = new TempDirectory();
        var path = temp.Combine("secrets.json");
        await File.WriteAllTextAsync(path, "{}", TestContext.Current.CancellationToken);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        await new PlainFileSecretStore(path).SetAsync("key", "value", TestContext.Current.CancellationToken);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }
}
