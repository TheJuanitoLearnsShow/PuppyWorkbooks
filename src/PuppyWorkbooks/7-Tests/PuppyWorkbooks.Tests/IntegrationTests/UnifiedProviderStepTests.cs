using System.Net;
using PuppyWorkbooks.Integration;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class UnifiedProviderStepTests
{
    [Fact]
    public async Task MemoryProvider_UsesOneStepForInputAndOutput()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "UnifiedProvider.xml");
        var definition = new IntegrationXmlSerializer().DeserializeFile(fixturePath);
        var outputRecords = new List<IntegrationRecord>();
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = "[{\"Name\":\"First\"},{\"Name\":\"Second\"}]",
            Action = record => outputRecords.Add(record)
        });

        var result = await runner.RunAsync(definition);

        Assert.Equal(2, outputRecords.Count);
        Assert.Equal("First", outputRecords[0]["Name"]);
        Assert.Equal("Second", outputRecords[1]["Name"]);
        Assert.Equal(2, result.Written);
        Assert.True((bool)result.FinalState!["sink.Status"]!);
    }

    [Fact]
    public async Task HttpProvider_EmitsSelectedResponseRows()
    {
        var handler = new FixedResponseHandler("""{"items":[{"Id":42,"Name":"Ada"}]}""");
        await using var provider = new HttpProvider(
            new HttpProviderSettings { BaseUrl = "https://example.test/api/" }, "customers", "GET", "$.items",
            httpClientFactory: new TestHttpClientFactory(handler));
        var input = new IntegrationRecord(new Dictionary<string, object?> { ["RequestId"] = 1 });
        var rows = new List<IntegrationRecord>();

        await foreach (var row in provider.IngestRowAsync(input))
            rows.Add(row);

        var response = Assert.Single(rows);
        Assert.Equal(42L, response["Id"]);
        Assert.Equal("Ada", response["Name"]);
        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task HttpProvider_PassesInputThroughWhenSuccessfulResponseIsEmpty()
    {
        var handler = new FixedResponseHandler(string.Empty);
        await using var provider = new HttpProvider(
            new HttpProviderSettings { BaseUrl = "https://example.test/api/" }, "archive", "POST",
            httpClientFactory: new TestHttpClientFactory(handler));
        var input = new IntegrationRecord(new Dictionary<string, object?> { ["Id"] = 7L, ["Name"] = "Puppy" });
        var rows = new List<IntegrationRecord>();

        await foreach (var row in provider.IngestRowAsync(input))
            rows.Add(row);

        Assert.Same(input, Assert.Single(rows));
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Contains("Puppy", handler.Body);
    }

    private sealed class FixedResponseHandler(string body) : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}