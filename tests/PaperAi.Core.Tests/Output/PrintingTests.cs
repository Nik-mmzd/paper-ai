using System.Text;
using PaperAi.Core.Issues;
using PaperAi.Core.Output;
using PaperAi.Core.Settings;
using PaperAi.Core.Storage;
using PaperAi.Core.Tests.Issues;

namespace PaperAi.Core.Tests.Output;

public class PrintingTests
{
    private static byte[] Pdf(string body) => Encoding.Latin1.GetBytes("%PDF-1.4\n%âãÏÓ\n" + body + "\n%%EOF\n");

    [Fact]
    public void Counts_page_objects_but_not_the_page_tree()
    {
        var pdf = Pdf("""
            1 0 obj <</Type /Catalog /Pages 2 0 R>> endobj
            2 0 obj <</Type /Pages /Kids [3 0 R 4 0 R 5 0 R] /Count 3>> endobj
            3 0 obj <</Type /Page /Parent 2 0 R /MediaBox [0 0 595 842]>> endobj
            4 0 obj <</Type/Page/Parent 2 0 R>> endobj
            5 0 obj <</Parent 2 0 R /Type /Page>> endobj
            6 0 obj <</Length 4>> stream
            \u0000ÿ\u0010x
            endstream endobj
            """);

        Assert.Equal(3, PdfPageCounter.Count(pdf));
    }

    [Fact]
    public void Falls_back_to_the_page_tree_count()
    {
        var pdf = Pdf("2 0 obj <</Type /Pages /Count 7 /Kids [8 0 R]>> endobj 9 0 obj <</Count 2 /Type /Pages>> endobj");

        Assert.Equal(7, PdfPageCounter.Count(pdf));
        Assert.Equal(0, PdfPageCounter.Count([]));
        Assert.Equal(0, PdfPageCounter.Count(Encoding.ASCII.GetBytes("not a pdf")));
    }

    [Theory]
    [InlineData(RunTrigger.Scheduled, true)]
    [InlineData(RunTrigger.CommandLine, true)]
    [InlineData(RunTrigger.Manual, false)]
    [InlineData(RunTrigger.Cli, false)]
    public void Printing_is_only_for_unattended_runs(RunTrigger trigger, bool expected)
    {
        var output = new PrinterOutput(new FakeRenderer(), new FakePrinter());
        var settings = new AppSettings();

        Assert.False(output.IsEnabled(settings, trigger));
        settings.Output.PrintEnabled = true;
        Assert.Equal(expected, output.IsEnabled(settings, trigger));
    }

    [Fact]
    public async Task Prints_with_the_settings()
    {
        var printer = new FakePrinter { Pages = 4 };
        var output = new PrinterOutput(new FakeRenderer(), printer);
        var settings = new AppSettings();
        settings.Issue.PaperSize = "A5";
        settings.Output.PrinterName = "Kitchen";
        settings.Output.PrintCopies = 2;
        settings.Output.PrintTwoSided = true;
        settings.Output.PrintMaxPages = 6;

        var result = await output.WriteAsync(5, IssueTestKit.LoadSample("en"), settings, CancellationToken.None);

        Assert.Equal("Kitchen", result);
        Assert.Equal(new PrintRequest("A5", "Kitchen", 2, true, 6), printer.Requests.Single());
    }

    [Fact]
    public async Task An_issue_over_the_page_limit_is_not_printed()
    {
        var output = new PrinterOutput(new FakeRenderer(), new FakePrinter { Pages = 12 });
        var settings = new AppSettings();
        settings.Output.PrintMaxPages = 8;

        var e = await Assert.ThrowsAsync<PageLimitExceededException>(() => output.WriteAsync(5, IssueTestKit.LoadSample("en"), settings, CancellationToken.None));
        var result = OutputResult.Failed(output.Id, e);

        Assert.Equal((12, 8), (e.Pages, e.Limit));
        Assert.Equal((12, 8, "Default"), (result.Pages, result.PageLimit, result.Path));
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Failed_outputs_keep_what_the_interface_needs()
    {
        var unavailable = OutputResult.Failed(OutputIds.Print, new PrinterUnavailableException("Office"));
        var other = OutputResult.Failed(OutputIds.Pdf, new IOException("disk full"));

        Assert.True(unavailable.PrinterUnavailable);
        Assert.Equal("Office", unavailable.Path);
        Assert.Equal((null, false, "disk full"), (other.Path, other.PrinterUnavailable, other.Error));
    }

    private sealed class FakeRenderer : IIssueRenderer
    {
        public Task<string> RenderTextAsync(IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct) =>
            Task.FromResult("text");

        public Task<string> RenderHtmlFileAsync(IssueData issue, long issueId, string templateId, IssueSettings layout, CancellationToken ct) =>
            Task.FromResult($"render/{templateId}/issue-{issueId}.html");
    }

    private sealed class FakePrinter : IIssuePrinter
    {
        public int Pages { get; init; } = 1;

        public List<PrintRequest> Requests { get; } = [];

        public Task PrintToPdfAsync(string htmlPath, string pdfPath, string paperSize, CancellationToken ct) => Task.CompletedTask;

        public Task<PrintResult> PrintAsync(string htmlPath, PrintRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            var name = string.IsNullOrEmpty(request.PrinterName) ? "Default" : request.PrinterName;
            return Task.FromResult(new PrintResult(request.MaxPages is not { } max || Pages <= max, Pages, name));
        }

        public Task<PrinterList> GetPrintersAsync(CancellationToken ct) => Task.FromResult(new PrinterList(["Default", "Kitchen"], "Default"));
    }
}
