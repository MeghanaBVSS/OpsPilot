using System.Net;
using System.Text.Json;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;
using OpsPilot.Infrastructure.Copilot;

namespace OpsPilot.Tests.Copilot;

public class ProviderTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return send(request, token);
        }
    }

    private static CopilotOptions Options(int retries = 0, bool enabled = true) => new()
    {
        Provider = "OpenAICompatible", Model = "test-model", Endpoint = "https://provider.invalid/v1/chat/completions",
        MaxRetries = retries, AllowExternalRequests = enabled, TimeoutSeconds = 1
    };
    private static readonly CopilotPrompt Prompt = new("v1", "Trusted", "Untrusted");
    private static OpenAiCompatibleProvider Provider(FakeHandler handler, CopilotOptions options) =>
        new(new HttpClient(handler), options, () => "synthetic-test-only");

    [Fact]
    public async Task NoOptInOrMissingKeyNeverSends()
    {
        var handler = new FakeHandler((_,_) => throw new InvalidOperationException());
        var disabled = Provider(handler, Options(enabled: false));
        Assert.Equal(CopilotFailure.NotConfigured,
            (await Assert.ThrowsAsync<CopilotException>(() => disabled.GenerateAsync(Prompt,default))).Failure);
        var missing = new OpenAiCompatibleProvider(new HttpClient(handler), Options(), () => null);
        await Assert.ThrowsAsync<CopilotException>(() => missing.GenerateAsync(Prompt, default));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task TransientRetryPreservesRolesAndTracksTokens()
    {
        var count = 0;
        var handler = new FakeHandler(async (request, token) =>
        {
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            var root = body.RootElement;
            Assert.False(root.GetProperty("store").GetBoolean());
            Assert.Equal("Trusted", root.GetProperty("messages")[0].GetProperty("content").GetString());
            Assert.Equal("user", root.GetProperty("messages")[1].GetProperty("role").GetString());
            Assert.Equal("json_schema", root.GetProperty("response_format").GetProperty("type").GetString());
            if (count++ == 0) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"choices":[{"finish_reason":"stop","message":{"content":"{}"}}],"usage":{"prompt_tokens":21,"completion_tokens":8}}""")
            };
        });
        var reply = await Provider(handler, Options(1)).GenerateAsync(Prompt, default);
        Assert.Equal(1, reply.Retries);
        Assert.Equal(21, reply.Usage!.Input);
        Assert.Equal(8, reply.Usage.Output);
    }

    [Theory]
    [InlineData(429, CopilotFailure.RateLimited, 2)]
    [InlineData(503, CopilotFailure.Unavailable, 2)]
    [InlineData(401, CopilotFailure.Unavailable, 1)]
    [InlineData(200, CopilotFailure.InvalidOutput, 1)]
    public async Task BoundsRetriesAndHidesErrorBodies(int code, CopilotFailure expected, int calls)
    {
        var handler = new FakeHandler((_,_) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)code)
        {
            Content = new StringContent("sensitive provider detail")
        }));
        var ex = await Assert.ThrowsAsync<CopilotException>(() => Provider(handler, Options(1)).GenerateAsync(Prompt, default));
        Assert.Equal(expected, ex.Failure);
        Assert.Equal(calls, handler.Calls);
        Assert.DoesNotContain("sensitive", ex.Message);
    }

    [Fact]
    public async Task TimeoutIsDifferentFromCallerCancellation()
    {
        var handler = new FakeHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        });
        var provider = Provider(handler, Options());
        var ex = await Assert.ThrowsAsync<CopilotException>(() => provider.GenerateAsync(Prompt, default));
        Assert.Equal(CopilotFailure.Timeout, ex.Failure);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GenerateAsync(Prompt, new CancellationToken(true)));
    }
}
