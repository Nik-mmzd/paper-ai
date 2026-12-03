using System.Net;
using System.Text;
using PaperAi.Core.Llm;

namespace PaperAi.Core.Tests.Llm;

public class ModelListTests
{
    private const string Key = "sk-ant-TEST-SECRET-42";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    // Shape of Anthropic's GET /v1/models answer (abridged from the API reference).
    private const string AnthropicModels = """
        {"data":[
          {"type":"model","id":"claude-opus-5-5","display_name":"Claude Opus 5.5","created_at":"2026-09-21T00:00:00Z",
           "lifecycle":"active","line":"opus","max_input_tokens":1000000,"max_tokens":128000,"capabilities":{"thinking":{"supported":true}}},
          {"type":"model","id":"claude-haiku-5-5","display_name":"Claude Haiku 5.5","created_at":"2026-09-21T00:00:00Z",
           "lifecycle":"active","line":"haiku","max_input_tokens":1000000,"max_tokens":128000,"capabilities":null}
        ],"first_id":"claude-opus-5-5","has_more":false,"last_id":"claude-haiku-5-5"}
        """;

    [Fact]
    public async Task Anthropic_list_sends_the_version_header_and_asks_for_all_models()
    {
        var handler = new Handler(HttpStatusCode.OK, AnthropicModels);

        var models = await new LlmModelLister(new HttpClient(handler)).ListModelDetailsAsync("https://api.anthropic.com/v1", Key, Ct);

        var request = handler.Request!;
        Assert.Equal("https://api.anthropic.com/v1/models?limit=1000", request.RequestUri!.ToString());
        Assert.Equal(LlmModelLister.AnthropicVersion, Assert.Single(request.Headers.GetValues("anthropic-version")));
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal(["claude-haiku-5-5", "claude-opus-5-5"], models.Select(m => m.Id));
        Assert.All(models, m => Assert.Null(m.Price));
    }

    [Theory]
    [InlineData("https://openrouter.ai/api/v1")]
    [InlineData("http://localhost:11434/v1")]
    [InlineData("https://proxy.example/anthropic/v1")]
    public async Task Other_providers_get_neither_the_header_nor_the_limit(string baseUrl)
    {
        var handler = new Handler(HttpStatusCode.OK, """{"data":[{"id":"m"}]}""");

        await new LlmModelLister(new HttpClient(handler)).ListModelDetailsAsync(baseUrl, Key, Ct);

        Assert.Equal(baseUrl + "/models", handler.Request!.RequestUri!.ToString());
        Assert.False(handler.Request.Headers.Contains("anthropic-version"));
    }

    [Fact]
    public async Task Error_shows_the_provider_answer_but_not_the_key()
    {
        const string answer = """{"type":"error","error":{"type":"invalid_request_error","message":"Your credit balance is too low to access the Anthropic API."}}""";
        var handler = new Handler(HttpStatusCode.BadRequest, answer);

        var e = await Assert.ThrowsAsync<LlmException>(() =>
            new LlmModelLister(new HttpClient(handler)).ListModelDetailsAsync("https://api.anthropic.com/v1", Key, Ct));

        Assert.Contains("HTTP 400", e.Message);
        Assert.Contains("credit balance is too low", e.Message);
        Assert.DoesNotContain(Key, e.ToString());
        Assert.DoesNotContain("Bearer", e.Message);
    }

    [Fact]
    public async Task Long_error_answers_are_cut()
    {
        var handler = new Handler(HttpStatusCode.InternalServerError, new string('x', 5000));

        var e = await Assert.ThrowsAsync<LlmException>(() =>
            new LlmModelLister(new HttpClient(handler)).ListModelDetailsAsync("https://p.example/v1", Key, Ct));

        Assert.Contains("HTTP 500", e.Message);
        Assert.InRange(e.Message.Length, 600, 700);
        Assert.EndsWith("…", e.Message);
    }

    [Fact]
    public async Task Empty_error_answer_keeps_the_short_message()
    {
        var handler = new Handler(HttpStatusCode.Unauthorized, "");

        var e = await Assert.ThrowsAsync<LlmException>(() =>
            new LlmModelLister(new HttpClient(handler)).ListModelDetailsAsync("https://p.example/v1", Key, Ct));

        Assert.Equal("The model provider returned HTTP 401 for the model list.", e.Message);
    }
}
