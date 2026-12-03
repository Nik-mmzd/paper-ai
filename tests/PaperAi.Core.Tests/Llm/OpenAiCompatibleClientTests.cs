using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using PaperAi.Core.Llm;

namespace PaperAi.Core.Tests.Llm;

public class OpenAiCompatibleClientTests
{
    private const string SecretKey = "sk-test-SECRET-123";

    private static string Completion(string content) =>
        """{"id":"x","object":"chat.completion","created":1,"model":"m","choices":[{"index":0,"message":{"role":"assistant","content":"""
        + System.Text.Json.JsonSerializer.Serialize(content)
        + """},"finish_reason":"stop"}],"usage":{"prompt_tokens":11,"completion_tokens":7,"total_tokens":18}}""";

    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Bodies.Add(body);
            Requests.Add(request);
            return respond(request, body);
        }
    }

    private sealed class SlowHandler(Func<int, TimeSpan> delay, Func<int> count) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = count();
            await Task.Delay(delay(n == 0 ? 1 : n), ct);
            return Json(HttpStatusCode.OK, Completion("{}"));
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string body) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static OpenAiCompatibleClient Client(Handler handler, FakeTimeProvider? time = null, int parallel = 2) =>
        new("https://llm.example/v1", SecretKey, "test-model", new AdaptiveLimiter(parallel), time ?? new FakeTimeProvider(),
            NullLogger.Instance, new LlmClientOptions { DefaultRateLimitWait = TimeSpan.Zero }, new HttpClient(handler));

    private static readonly LlmRequest Request = new("system", "user", "schema_name", """{"type":"object"}""");

    [Fact]
    public async Task Sends_schema_and_reads_answer_and_usage()
    {
        var handler = new Handler((_, _) => Json(HttpStatusCode.OK, Completion("""{"ok":true}""")));

        var response = await Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal("""{"ok":true}""", response.Content);
        Assert.Equal(11, response.PromptTokens);
        Assert.Equal(7, response.CompletionTokens);
        Assert.Contains("json_schema", handler.Bodies[0]);
        Assert.Equal("https://llm.example/v1/chat/completions", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task Falls_back_to_json_mode_then_text_and_remembers()
    {
        var handler = new Handler((_, body) => body.Contains("\"response_format\"", StringComparison.Ordinal)
            ? Json(HttpStatusCode.BadRequest, """{"error":{"message":"response_format not supported"}}""")
            : Json(HttpStatusCode.OK, Completion("{}")));
        var client = Client(handler);

        await client.CompleteAsync(Request, TestContext.Current.CancellationToken);
        await client.CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Contains("json_schema", handler.Bodies[0]);
        Assert.Contains("json_object", handler.Bodies[1]);
        Assert.DoesNotContain("response_format", handler.Bodies[2]);
        Assert.DoesNotContain("response_format", handler.Bodies[3]);
        Assert.Equal(4, handler.Bodies.Count);
    }

    [Fact]
    public async Task Drops_temperature_when_the_model_rejects_it_and_keeps_the_schema()
    {
        var handler = new Handler((_, body) => body.Contains("\"temperature\"", StringComparison.Ordinal)
            ? Json(HttpStatusCode.BadRequest, """{"error":{"message":"temperature: only the default value 1 is supported"}}""")
            : Json(HttpStatusCode.OK, Completion("{}")));
        var client = Client(handler);

        await client.CompleteAsync(Request, TestContext.Current.CancellationToken);
        await client.CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(3, handler.Bodies.Count);
        Assert.All(handler.Bodies, b => Assert.Contains("json_schema", b));
        Assert.DoesNotContain("temperature", handler.Bodies[2]);
    }

    [Fact]
    public async Task Waits_on_429_with_retry_after_and_retries()
    {
        var calls = 0;
        var handler = new Handler((_, _) =>
        {
            if (++calls == 1)
            {
                var r = Json(HttpStatusCode.TooManyRequests, """{"error":{"message":"slow down"}}""");
                r.Headers.TryAddWithoutValidation("Retry-After", "0");
                return r;
            }

            return Json(HttpStatusCode.OK, Completion("{}"));
        });
        var limiter = new AdaptiveLimiter(4);
        var client = new OpenAiCompatibleClient("https://llm.example/v1", SecretKey, "m", limiter, new FakeTimeProvider(),
            NullLogger.Instance, new LlmClientOptions(), new HttpClient(handler));

        await client.CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
        Assert.Equal(2, limiter.Limit);
    }

    [Fact]
    public async Task Gives_up_when_the_provider_asks_to_wait_too_long()
    {
        var handler = new Handler((_, _) =>
        {
            var r = Json(HttpStatusCode.TooManyRequests, """{"error":{"type":"FreeUsageLimitError","message":"limit reached"}}""");
            r.Headers.TryAddWithoutValidation("Retry-After", "3600");
            return r;
        });

        var e = await Assert.ThrowsAsync<LlmRateLimitException>(() => Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.Contains("limit reached", e.Message);
        Assert.Equal(TimeSpan.FromHours(1), e.RetryAfter);
    }

    [Fact]
    public async Task Errors_never_contain_the_key()
    {
        var handler = new Handler((_, _) => Json(HttpStatusCode.Unauthorized, """{"error":{"message":"invalid key"}}"""));

        var e = await Assert.ThrowsAsync<LlmException>(() => Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.Contains("401", e.Message);
        Assert.DoesNotContain(SecretKey, e.ToString());
        Assert.Equal("Bearer", handler.Requests[0].Headers.Authorization?.Scheme);
    }

    [Fact]
    public async Task Empty_answer_is_an_error()
    {
        var handler = new Handler((_, _) => Json(HttpStatusCode.OK, Completion("")));

        await Assert.ThrowsAsync<LlmException>(() => Client(handler).CompleteAsync(Request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Pause_holds_back_every_request_until_it_ends()
    {
        var time = new FakeTimeProvider();
        var limiter = new AdaptiveLimiter(4, time);
        limiter.PauseFor(TimeSpan.FromSeconds(30));

        var waiting = limiter.AcquireAsync(TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(waiting.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(31));
        using var slot = await waiting.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Rate_limited_requests_do_not_hammer_the_provider()
    {
        var time = new FakeTimeProvider();
        var calls = 0;
        var callTimes = new System.Collections.Concurrent.ConcurrentQueue<DateTimeOffset>();
        var handler = new Handler((_, _) =>
        {
            callTimes.Enqueue(time.GetUtcNow());
            Interlocked.Increment(ref calls);
            var r = Json(HttpStatusCode.TooManyRequests, """{"error":{"message":"upstream busy"}}""");
            r.Headers.TryAddWithoutValidation("Retry-After", "20");
            return r;
        });
        var limiter = new AdaptiveLimiter(1, time);
        var client = new OpenAiCompatibleClient("https://llm.example/v1", SecretKey, "m", limiter, time,
            NullLogger.Instance, new LlmClientOptions(), new HttpClient(handler));
        var ct = TestContext.Current.CancellationToken;

        var requests = Enumerable.Range(0, 5).Select(_ => client.CompleteAsync(Request, ct)).ToList();

        // One request was sent; it and the four queued ones wait for the provider's 20 s. The clock may only move
        // once the pause is set, otherwise the pause would count from the moved clock.
        await WaitUntilAsync(() => Volatile.Read(ref calls) == 1 && limiter.ResumeAt > time.GetUtcNow(), ct);
        await Task.Delay(100, ct);
        Assert.Equal(1, Volatile.Read(ref calls));

        // Move the clock a second at a time: under load a waiting request may set its timer only after a step, and a
        // single jump would leave that timer waiting forever.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (Volatile.Read(ref calls) < 2)
        {
            Assert.True(DateTime.UtcNow < deadline, "The second request was not sent.");
            time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10, ct);
        }

        var times = callTimes.ToArray();
        Assert.True(times[1] - times[0] >= TimeSpan.FromSeconds(20), $"The second request came after {times[1] - times[0]}.");
        await Task.Delay(100, ct);
        Assert.Equal(2, Volatile.Read(ref calls));
        Assert.All(requests, r => Assert.False(r.IsCompleted));
    }

    /// <summary>Waits for background work to reach a state; real time, because the work runs on the thread pool.</summary>
    private static async Task WaitUntilAsync(Func<bool> condition, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The expected state was not reached in time.");
            await Task.Delay(10, ct);
        }
    }

    [Fact]
    public async Task Timeout_lowers_parallelism_and_retries()
    {
        var calls = 0;
        var handler = new SlowHandler(n => n == 1 ? TimeSpan.FromSeconds(5) : TimeSpan.Zero, () => Interlocked.Increment(ref calls));
        var limiter = new AdaptiveLimiter(4);
        var client = new OpenAiCompatibleClient("https://llm.example/v1", SecretKey, "m", limiter, new FakeTimeProvider(),
            NullLogger.Instance, new LlmClientOptions { RequestTimeout = TimeSpan.FromMilliseconds(300) }, new HttpClient(handler));

        var response = await client.CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal("{}", response.Content);
        Assert.Equal(2, limiter.Limit);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Repeated_timeouts_at_one_request_fail()
    {
        var handler = new SlowHandler(_ => TimeSpan.FromSeconds(5), () => 0);
        var client = new OpenAiCompatibleClient("https://llm.example/v1", SecretKey, "m", new AdaptiveLimiter(1), new FakeTimeProvider(),
            NullLogger.Instance, new LlmClientOptions { RequestTimeout = TimeSpan.FromMilliseconds(200) }, new HttpClient(handler));

        var e = await Assert.ThrowsAsync<LlmException>(() => client.CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.Contains("did not answer", e.Message);
    }

    [Fact]
    public async Task Limiter_reduces_down_to_one()
    {
        var limiter = new AdaptiveLimiter(4);

        Assert.True(limiter.Reduce());
        Assert.True(limiter.Reduce());
        Assert.False(limiter.Reduce());
        Assert.Equal(1, limiter.Limit);

        using var slot = await limiter.AcquireAsync(TestContext.Current.CancellationToken);
        var second = limiter.AcquireAsync(TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.False(second.IsCompleted);
    }
}
