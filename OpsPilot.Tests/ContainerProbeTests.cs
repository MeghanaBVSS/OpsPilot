using System.Net;
using OpsPilot.Domain.Entities;
using OpsPilot.Infrastructure.Monitoring;

namespace OpsPilot.Tests;

public sealed class ContainerProbeTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public Uri? Requested { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requested = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData("http://simulator:17001/", "http://simulator:17001/health", true)]
    [InlineData("http://simulator:17001/", "http://localhost:17001/health", false)]
    [InlineData("http://simulator:17001/", "http://simulator:17001/simulation/down", false)]
    [InlineData("http://simulator:17001/", "http://simulator:17001/health?target=sql", false)]
    [InlineData("http://simulator:17001/", "http://user@simulator:17001/health", false)]
    [InlineData("http://simulator:17001/", "http://sql:1433/health", false)]
    [InlineData("http://localhost:17001/", "http://localhost:17001/health", true)]
    [InlineData(null, "http://localhost:7001/health", true)]
    [InlineData(null, "http://simulator:17001/health", false)]
    public async Task OnlyTheConfiguredProbeIsContacted(string? target, string address, bool allowed)
    {
        using var recorder = new Recorder();
        using var client = new HttpClient(recorder) { BaseAddress = target == null ? null : new Uri(target) };
        await new HttpHealthCheckExecutor(client).ExecuteAsync(new MonitoredService { HealthCheckUrl = address });
        Assert.Equal(allowed ? address : null, recorder.Requested?.AbsoluteUri);
    }
}
