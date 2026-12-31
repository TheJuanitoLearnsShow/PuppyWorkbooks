using System.Net;
using System.Text.Json;
using System.Threading.Tasks.Dataflow;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.TPL.ExternalData;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class TPLExternalDataProviderTests
{
    [Fact]
    public async Task JsonAndXmlInputsReadSelectedRows()
    {
        await using var json =
            JsonInputDataProvider.FromText("{\"items\":[{\"Name\":\"A\"},{\"Name\":\"B\"}]}", "$.items[*]");
        await using var xml = XmlInputDataProvider.FromText(
            "<root><item id=\"1\"><Name>A</Name></item><item id=\"2\"><Name>B</Name></item></root>", "item");

        var jsonRows = await RunAsync(json, Record());
        var xmlRows = await RunAsync(xml, Record());

        Assert.Equal(new[] { "A", "B" }, jsonRows.Select(row => row["Name"]));
        Assert.Equal(new[] { "1", "2" }, xmlRows.Select(row => row["id"]));
        Assert.Equal(new[] { "A", "B" }, xmlRows.Select(row => row["Name"]));
    }

    [Fact]
    public async Task FileInputsSupportFilesOptionsAndMask()
    {
        var directory = CreateDirectory();
        try
        {
            var jsonPath = Path.Combine(directory, "input.json");
            var xmlPath = Path.Combine(directory, "input.xml");
            await File.WriteAllTextAsync(jsonPath, "[{\"Name\":\"Json\"}]");
            await File.WriteAllTextAsync(xmlPath, "<root><row><Name>Xml</Name></row></root>");
            await using var json = new JsonInputDataProvider(new JsonInputProviderOptions
                { FilePath = jsonPath, JsonPath = "$[*]" });
            await using var xml = new XmlInputDataProvider(new XmlInputProviderOptions
                { FilePath = xmlPath, XmlItemElement = "row" });
            await using var files = new FileSystemInputDataProvider(directory, true, true, true, "*.json");

            Assert.Equal("Json", Assert.Single(await RunAsync(json, Record()))["Name"]);
            Assert.Equal("Xml", Assert.Single(await RunAsync(xml, Record()))["Name"]);
            var file = Assert.Single(await RunAsync(files, Record()));
            Assert.Equal("input.json", file["FileName"]);
            Assert.Equal(new FileInfo(jsonPath).Length, file["FileSizeInBytes"]);
            Assert.IsType<DateTime>(file["FileCreatedDate"]);
            Assert.IsType<DateTime>(file["FileLastModifiedDate"]);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task JsonAndXmlOutputsWriteOrderedRowsOnlyOnDisposal()
    {
        var directory = CreateDirectory();
        try
        {
            var jsonPath = Path.Combine(directory, "output.json");
            var xmlPath = Path.Combine(directory, "output.xml");
            var records = new[] { Record(("Name", "A & B")), Record(("Name", "C")) };
            var json = new JsonOutputDataProvider(new JsonOutputProviderOptions { FilePath = jsonPath });
            var xml = new XmlOutputDataProvider(new XmlOutputProviderOptions
                { FilePath = xmlPath, XmlRootElement = "Rows", XmlRecordElement = "Row" });
            var jsonRows = await RunAsync(json, records);
            var xmlRows = await RunAsync(xml, records);

            Assert.False(File.Exists(jsonPath));
            Assert.False(File.Exists(xmlPath));
            Assert.Equal(new[] { 1, 2 }, jsonRows.Select(row => Convert.ToInt32(row["LineNumber"])));
            Assert.Equal(new[] { 1, 2 }, xmlRows.Select(row => Convert.ToInt32(row["LineNumber"])));
            Assert.All(jsonRows, row => Assert.Equal(jsonPath, row["FilePath"]));
            Assert.All(xmlRows, row => Assert.Equal(xmlPath, row["FilePath"]));
            Assert.True(json.LastOutputStatus!.Succeeded);
            Assert.True(xml.LastOutputStatus!.Succeeded);
            await json.DisposeAsync();
            await xml.DisposeAsync();
            await json.DisposeAsync();
            await xml.DisposeAsync();

            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
            Assert.Equal(new[] { "A & B", "C" },
                document.RootElement.EnumerateArray().Select(row => row.GetProperty("Name").GetString()));
            var root = XDocument.Load(xmlPath).Root!;
            Assert.Equal("Rows", root.Name.LocalName);
            Assert.Equal(new[] { "A & B", "C" }, root.Elements("Row").Select(row => row.Element("Name")!.Value));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task EmptyOutputStillCreatesJsonAndXmlOnDisposal()
    {
        var directory = CreateDirectory();
        try
        {
            var jsonPath = Path.Combine(directory, "empty.json");
            var xmlPath = Path.Combine(directory, "empty.xml");
            var json = new JsonOutputDataProvider(jsonPath);
            var xml = new XmlOutputDataProvider(xmlPath);
            Assert.Empty(await RunAsync(json));
            Assert.Empty(await RunAsync(xml));
            await json.DisposeAsync();
            await xml.DisposeAsync();
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath));
            Assert.Equal(0, document.RootElement.GetArrayLength());
            Assert.Empty(XDocument.Load(xmlPath).Root!.Elements());
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task MemoryAndMockPreserveProviderSemanticsAndOrder()
    {
        var observed = new List<string?>();
        await using var input = new MemoryDataProvider("[{\"Name\":\"A\"},{\"Name\":\"B\"}]");
        var rows = await RunAsync(input, Record(("Context", "original")));
        Assert.Equal(new[] { "A", "B" }, rows.Select(row => row["Name"]));
        Assert.All(rows, row => Assert.Equal("original", row["Context"]));

        await using var output = new MemoryDataProvider(action: row => observed.Add((string?)row["Name"]));
        var passed = await RunAsync(output, rows.ToArray());
        Assert.Equal(new[] { "A", "B" }, observed);
        Assert.Same(rows[0], passed[0]);
        Assert.True(output.LastOutputStatus!.Succeeded);
        await using var mock = new MockOutputDataProvider();
        var mocked = await RunAsync(mock, passed.ToArray());
        Assert.Same(passed[0], mocked[0]);
        Assert.Equal(0, mock.LastOutputStatus!.AffectedRows);
    }

    [Fact]
    public async Task HttpSendsInputAndReturnsParsedResponseAndStatus()
    {
        using var handler = new RecordingHandler();
        using var client = new HttpClient(handler);
        await using var provider = new HttpDataProvider(new HttpProviderSettings { BaseUrl = "https://example.test/" },
            "items", "POST", "$.items[*]", httpClientFactory: new ClientFactory(client));
        var rows = await RunAsync(provider, Record(("Name", "A")), Record(("Name", "B")));
        Assert.Equal(new[] { "A", "B" }, handler.Names);
        Assert.Equal(new[] { "A", "B" }, rows.Select(row => row["Name"]));
        Assert.True(provider.LastOutputStatus!.Succeeded);
    }

    [Fact]
    public async Task HttpFailurePassesRecordThroughAndExposesFailureStatus()
    {
        using var handler = new FailureHandler();
        using var client = new HttpClient(handler);
        await using var provider = new HttpDataProvider(new HttpProviderSettings { BaseUrl = "https://example.test/" },
            "items", "POST", httpClientFactory: new ClientFactory(client));
        var record = Record(("Name", "A"));
        Assert.Same(record, Assert.Single(await RunAsync(provider, record)));
        Assert.False(provider.LastOutputStatus!.Succeeded);
        Assert.Contains("503", provider.LastOutputStatus.Message);
    }

    [Fact]
    public async Task SqlExecutesParameterizedQueriesAndDisposesConnection()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE Items (Name TEXT NOT NULL); INSERT INTO Items VALUES ('A'), ('B');";
            await command.ExecuteNonQueryAsync();
        }

        var provider = new SqlDataProvider(connection, query: "SELECT Name FROM Items WHERE Name = @selected",
            parameters: [new SqlParameterOption { Name = "selected", FromField = "Name" }]);
        var rows = await RunAsync(provider, Record(("Name", "B")), Record(("Name", "A")));
        Assert.Equal(new[] { "B", "A" }, rows.Select(row => row["Name"]));
        Assert.True(provider.LastOutputStatus!.Succeeded);
        await provider.DisposeAsync();
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
    }

    [Fact]
    public async Task SqlWritesRowsAndPassesRecordsThrough()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE Items (Name TEXT NOT NULL)";
            await command.ExecuteNonQueryAsync();
        }

        await using var provider = new SqlDataProvider(connection, tableName: "Items");
        var records = new[] { Record(("Name", "A")), Record(("Name", "B")) };
        var rows = await RunAsync(provider, records);
        Assert.Same(records[0], rows[0]);
        Assert.Same(records[1], rows[1]);
        Assert.Equal(1, provider.LastOutputStatus!.AffectedRows);
        await using var query = connection.CreateCommand();
        query.CommandText = "SELECT group_concat(Name, ',') FROM Items";
        Assert.Equal("A,B", await query.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ServiceBusCanBeCancelledWithoutConnecting()
    {
        await using var provider = new ServiceBusInputDataProvider(
            "Endpoint=sb://example.servicebus.windows.net/;SharedAccessKeyName=test;SharedAccessKey=YWJjZA==", "topic",
            "subscription");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var block = provider.CreateBlock(1, 1, cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => block.Completion);
        Assert.False(await block.SendAsync(Record()));
    }

    [Fact]
    public async Task BlockValidatesOptionsAndCanOnlyBeCreatedOnce()
    {
        var provider = new MockOutputDataProvider();
        Assert.Throws<ArgumentOutOfRangeException>(() => provider.CreateBlock(0, 1, CancellationToken.None));
        Assert.Throws<ArgumentOutOfRangeException>(() => provider.CreateBlock(1, 0, CancellationToken.None));
        var block = provider.CreateBlock(DataflowBlockOptions.Unbounded, 4, CancellationToken.None);
        Assert.Throws<InvalidOperationException>(() => provider.CreateBlock(1, 1, CancellationToken.None));
        block.Complete();
        await block.Completion;
        await provider.DisposeAsync();
        await provider.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => provider.CreateBlock(1, 1, CancellationToken.None));
    }

    [Fact]
    public async Task FaultsAndDisposalFailuresArePropagated()
    {
        await using var input = JsonInputDataProvider.FromText("not json");
        var block = input.CreateBlock(1, 1, CancellationToken.None);
        Assert.True(await block.SendAsync(Record()));
        block.Complete();
        await Assert.ThrowsAnyAsync<JsonException>(() => block.Completion);

        var path = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}", "out.json");
        var output = new JsonOutputDataProvider(path);
        Assert.Empty(await RunAsync(output));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(async () => await output.DisposeAsync());
    }

    [Fact]
    public async Task BlockHonorsOutputBackpressure()
    {
        await using var provider = new MockOutputDataProvider();
        var block = provider.CreateBlock(1, 4, CancellationToken.None);
        Assert.True(await block.SendAsync(Record(("Value", 1))));
        Assert.True(await block.OutputAvailableAsync());
        var secondSend = block.SendAsync(Record(("Value", 2)));
        await Assert.ThrowsAsync<TimeoutException>(() => secondSend.WaitAsync(TimeSpan.FromMilliseconds(100)));
        Assert.Equal(1, (await block.ReceiveAsync())["Value"]);
        Assert.True(await secondSend.WaitAsync(TimeSpan.FromSeconds(5)));
        block.Complete();
        Assert.Equal(2, (await block.ReceiveAsync())["Value"]);
        await block.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static IntegrationRecord Record(params (string Name, object? Value)[] fields) =>
        new(fields.ToDictionary(field => field.Name, field => field.Value, StringComparer.OrdinalIgnoreCase));

    private static string CreateDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"PuppyWorkbooks-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static async Task<List<IntegrationRecord>> RunAsync(ExternalDataProvider provider,
        params IntegrationRecord[] records)
    {
        var block = provider.CreateBlock(2, 4, CancellationToken.None);
        var results = CollectAsync(block);
        foreach (var record in records)
            Assert.True(await block.SendAsync(record).WaitAsync(TimeSpan.FromSeconds(5)));
        block.Complete();
        return await results.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private static async Task<List<IntegrationRecord>> CollectAsync(
        TransformManyBlock<IntegrationRecord, IntegrationRecord> block)
    {
        var results = new List<IntegrationRecord>();
        while (await block.OutputAvailableAsync())
            results.Add(await block.ReceiveAsync());
        await block.Completion;
        return results;
    }

    private sealed class ClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<string?> Names { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            using var document = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var name = document.RootElement.GetProperty("Name").GetString();
            Names.Add(name);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { items = new[] { new { Name = name } } }))
            };
        }
    }

    private sealed class FailureHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                { Content = new StringContent("unavailable") });
    }
}