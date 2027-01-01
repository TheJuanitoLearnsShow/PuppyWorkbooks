using System.Globalization;
using System.Threading.Tasks.Dataflow;
using CsvHelper;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.TPL.ExternalData;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class TPLCSVOutputDataProviderTests
{
    [Fact]
    public async Task CSVOutputDataProvider_WritesRowsInOrderWithEscapingInvariantFormattingAndMetadata()
    {
        var path = CreateOutputPath();
        var originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");

        try
        {
            {
                await using var provider = new CSVOutputDataProvider(path);
                var block = provider.CreateBlock(2, 4, CancellationToken.None);
                var resultsTask = CollectResultsAsync(block);
                var records = new[]
                {
                    CreateRecord(("Name", "Alpha, \"A\""), ("Amount", 1234.5), ("Note", "first line\nsecond line")),
                    CreateRecord(("Name", "Beta"), ("Amount", 12.75), ("Note", "plain"))
                };

                foreach (var record in records)
                    Assert.True(await block.SendAsync(record));
                block.Complete();

                var results = await resultsTask;
                await block.Completion;
                Assert.Equal("Alpha, \"A\"", results[0]["Name"]);
                Assert.Equal("Beta", results[1]["Name"]);
                Assert.Equal(1, Convert.ToInt32(results[0]["LineNumber"]));
                Assert.Equal(2, Convert.ToInt32(results[1]["LineNumber"]));
                Assert.All(results, record => Assert.Equal(path, record["FilePath"]));
            }

            AssertCsvContents(path,
                ["Name", "Amount", "Note"],
                [
                    ["Alpha, \"A\"", "1234.5", "first line\nsecond line"],
                    ["Beta", "12.75", "plain"]
                ]);

            var movedPath = path + ".moved";
            File.Move(path, movedPath);
            File.Delete(movedPath);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public async Task CSVOutputDataProvider_CompletesWithoutCreatingAFileForEmptyInput()
    {
        var path = CreateOutputPath();
        await using var provider = new CSVOutputDataProvider(path);
        var block = provider.CreateBlock(1, 1, CancellationToken.None);
        block.Complete();

        Assert.False(await block.OutputAvailableAsync());
        await block.Completion.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task CSVOutputDataProvider_CancelsBlockCompletion()
    {
        var path = CreateOutputPath();
        using var cancellation = new CancellationTokenSource();
        await using var provider = new CSVOutputDataProvider(path);
        var block = provider.CreateBlock(1, 1, cancellation.Token);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => block.Completion);
    }

    [Fact]
    public async Task CSVOutputDataProvider_HonorsOutputBackpressure()
    {
        var path = CreateOutputPath();
        await using var provider = new CSVOutputDataProvider(path);
        var block = provider.CreateBlock(1, 1, CancellationToken.None);

        Assert.True(await block.SendAsync(CreateRecord(("Value", 1))));
        Assert.True(await block.OutputAvailableAsync());

        var secondSend = block.SendAsync(CreateRecord(("Value", 2)));
        await Assert.ThrowsAsync<TimeoutException>(async () =>
            await secondSend.WaitAsync(TimeSpan.FromMilliseconds(100)));

        Assert.Equal(1, (await block.ReceiveAsync())["Value"]);
        Assert.True(await secondSend.WaitAsync(TimeSpan.FromSeconds(5)));
        block.Complete();

        Assert.True(await block.OutputAvailableAsync());
        Assert.Equal(2, (await block.ReceiveAsync())["Value"]);
        Assert.False(await block.OutputAvailableAsync());
        await block.Completion;
    }

    [Fact]
    public async Task CSVOutputDataProvider_FaultsWhenOutputFileCannotBeCreated()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"PuppyWorkbooks-{Guid.NewGuid():N}");
        await using var provider = new CSVOutputDataProvider(Path.Combine(directory, "output.csv"));
        var block = provider.CreateBlock(1, 1, CancellationToken.None);

        Assert.True(await block.SendAsync(CreateRecord(("Value", 1))));
        block.Complete();

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => block.Completion);
    }

    private static IntegrationRecord CreateRecord(params (string Name, object? Value)[] fields) =>
        new(fields.ToDictionary(field => field.Name, field => field.Value, StringComparer.OrdinalIgnoreCase));

    private static string CreateOutputPath() =>
        Path.Combine(Path.GetTempPath(), $"PuppyWorkbooks-{Guid.NewGuid():N}.csv");

    private static async Task<List<IntegrationRecord>> CollectResultsAsync(
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> block)
    {
        var results = new List<IntegrationRecord>();
        while (await block.OutputAvailableAsync())
            results.Add(await block.ReceiveAsync());
        return results;
    }

    private static void AssertCsvContents(string path, string[] expectedHeaders, string[][] expectedRows)
    {
        using var reader = new StreamReader(path);
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);

        Assert.True(csv.Read());
        csv.ReadHeader();
        Assert.Equal(expectedHeaders, csv.HeaderRecord);

        foreach (var expectedRow in expectedRows)
        {
            Assert.True(csv.Read());
            Assert.Equal(expectedRow, expectedHeaders.Select(header => csv.GetField(header)).ToArray());
        }

        Assert.False(csv.Read());
    }
}