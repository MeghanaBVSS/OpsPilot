using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using OpsPilot.Application.DTOs.Copilot;
using OpsPilot.Application.Interfaces;
using OpsPilot.Application.Services.Copilot;

namespace OpsPilot.Infrastructure.Copilot;

public sealed class OpenAiCompatibleProvider(HttpClient client, CopilotOptions options, Func<string?> readKey)
    : ICopilotProvider
{
    public string Name => "OpenAICompatible";
    public string Model => options.Model is { Length: > 0 and <= 100 } model &&
        model.All(c => char.IsAsciiLetterOrDigit(c) || "-_.:/".Contains(c)) && !model.StartsWith("sk-")
        ? model : "unconfigured";

    public async Task<ProviderReply> GenerateAsync(CopilotPrompt prompt, CancellationToken token)
    {
        if (!options.AllowExternalRequests || options.Provider != Name || Model == "unconfigured" ||
            !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != Uri.UriSchemeHttps || endpoint.UserInfo != "" || endpoint.Query != "" || endpoint.Fragment != "")
            throw new CopilotException(CopilotFailure.NotConfigured);
        var key = readKey();
        if (string.IsNullOrWhiteSpace(key) || key.Any(char.IsWhiteSpace))
            throw new CopilotException(CopilotFailure.NotConfigured);

        var payload = new
        {
            model = Model, temperature = options.Temperature, max_completion_tokens = options.MaxCompletionTokens,
            store = false,
            messages = new[] { new { role = "system", content = prompt.SystemInstructions },
                new { role = "user", content = prompt.UserData } },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "incident_brief", strict = true,
                    schema = new
                    {
                        type = "object", additionalProperties = false,
                        required = new[] { "citations", "actions", "insufficient" },
                        properties = new
                        {
                            citations = new { type = "array", items = new { type = "string" } },
                            actions = new { type = "array", items = new { type = "string" } },
                            insufficient = new { type = "boolean" }
                        }
                    }
                }
            }
        };

        for (int attempt = 0; ; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            var delay = TimeSpan.FromMilliseconds(250 * (attempt + 1));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = JsonContent.Create(payload) };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.IsSuccessStatusCode)
                    return await Parse(response.Content, attempt, timeout.Token);

                var limited = response.StatusCode == HttpStatusCode.TooManyRequests;
                var after = response.Headers.RetryAfter;
                var wait = after?.Delta ?? (after?.Date - DateTimeOffset.UtcNow);
                if (attempt >= options.MaxRetries || wait > TimeSpan.FromSeconds(2) ||
                    !(limited || response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500))
                    throw new CopilotException(limited ? CopilotFailure.RateLimited : CopilotFailure.Unavailable, attempt);
                if (wait > delay) delay = wait.Value;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                if (attempt >= options.MaxRetries) throw new CopilotException(CopilotFailure.Timeout, attempt);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                if (attempt >= options.MaxRetries) throw new CopilotException(CopilotFailure.Unavailable, attempt);
            }
            await Task.Delay(delay, token);
        }
    }

    private async Task<ProviderReply> Parse(HttpContent content, int attempt, CancellationToken token)
    {
        // Bound the whole envelope, including chunked responses, before parsing JSON.
        var bytes = new byte[options.MaxResponseBytes * 3 + 4097];
        await using var stream = await content.ReadAsStreamAsync(token);
        var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken: token);
        if (length == bytes.Length) throw new CopilotException(CopilotFailure.InvalidOutput, attempt);
        try
        {
            using var document = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            var choice = root.GetProperty("choices")[0];
            var text = choice.GetProperty("message").GetProperty("content").GetString();
            if (choice.GetProperty("finish_reason").GetString() != "stop" || string.IsNullOrWhiteSpace(text))
                throw new CopilotException(CopilotFailure.InvalidOutput, attempt);
            TokenUsage? usage = null;
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object &&
                u.TryGetProperty("prompt_tokens", out var input) && u.TryGetProperty("completion_tokens", out var output) &&
                input.TryGetInt32(out int i) && output.TryGetInt32(out int o) && i >= 0 && o >= 0)
                usage = new(i, o);
            return new(text, usage, attempt);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new CopilotException(CopilotFailure.InvalidOutput, attempt);
        }
    }
}
