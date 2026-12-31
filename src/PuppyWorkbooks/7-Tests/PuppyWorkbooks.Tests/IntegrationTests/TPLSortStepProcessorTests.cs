using System.Text.Json;
using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.TPL.Worksheet;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class TPLSortStepProcessorTests
{
    [Theory]
    [InlineData(false, "two-first,two-second,ten")]
    [InlineData(true, "ten,two-first,two-second")]
    public async Task SortStepProcessor_SortsNumericallyAndStably(bool descending, string expectedOrder)
    {
        var block = CreateProcessor(descending: descending).CreateBlock(2, 4, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);
        var records = new[]
        {
            CreateRecord(("Name", "ten"), ("Rank", 10)),
            CreateRecord(("Name", "two-first"), ("Rank", 2)),
            CreateRecord(("Name", "two-second"), ("Rank", 2))
        };

        foreach (var record in records)
            Assert.True(await block.SendAsync(record));
        block.Complete();

        var results = await resultsTask;
        Assert.Equal(expectedOrder.Split(','), results.Select(record => record["Name"]));
        Assert.All(records, record => Assert.Contains(record, results));
        await block.Completion;
    }

    [Fact]
    public async Task SortStepProcessor_HandlesJsonNullAndCaseInsensitiveFields()
    {
        using var document = JsonDocument.Parse("2");
        var block = CreateProcessor("rAnK").CreateBlock(4, 1, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);
        var records = new[]
        {
            CreateRecord(("Rank", "10")),
            CreateRecord(("Rank", null)),
            CreateRecord(("Rank", document.RootElement.Clone())),
            CreateRecord(("Rank", 2d))
        };

        foreach (var record in records)
            Assert.True(await block.SendAsync(record));
        block.Complete();

        var results = await resultsTask;
        Assert.Same(records[1], results[0]);
        Assert.Same(records[2], results[1]);
        Assert.Same(records[3], results[2]);
        Assert.Same(records[0], results[3]);
        await block.Completion;
    }

    [Fact]
    public async Task SortStepProcessor_CompletesWithoutOutputForEmptyInput()
    {
        var block = CreateProcessor().CreateBlock(1, 1, CancellationToken.None);
        block.Complete();

        Assert.False(await block.OutputAvailableAsync());
        await block.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SortStepProcessor_FaultsWhenSortFieldIsMissing()
    {
        var block = CreateProcessor("Missing").CreateBlock(2, 1, CancellationToken.None);
        Assert.True(await block.SendAsync(CreateRecord(("Name", "record"))));
        block.Complete();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => block.Completion);
        Assert.Contains("Missing", exception.Message);
    }

    [Fact]
    public async Task SortStepProcessor_HonorsOutputBackpressure()
    {
        var block = CreateProcessor().CreateBlock(1, 1, CancellationToken.None);
        foreach (var rank in new[] { 3, 1, 2 })
            Assert.True(await block.SendAsync(CreateRecord(("Rank", rank))));
        block.Complete();

        var results = await CollectResultsAsync(block);

        Assert.Equal(new[] { 1d, 2d, 3d }, results.Select(record => Convert.ToDouble(record["Rank"])));
        await block.Completion;
    }

    [Fact]
    public async Task SortStepProcessor_CancelsInputAndOutput()
    {
        using var cancellation = new CancellationTokenSource();
        var block = CreateProcessor().CreateBlock(1, 1, cancellation.Token);
        Assert.True(await block.SendAsync(CreateRecord(("Rank", 1))));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await block.Completion);
    }

    [Fact]
    public async Task SortStepProcessor_PropagatesInputFault()
    {
        var block = CreateProcessor().CreateBlock(1, 1, CancellationToken.None);
        var failure = new InvalidOperationException("upstream failed");
        ((IDataflowBlock)block).Fault(failure);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => block.Completion);
        Assert.Equal(failure.Message, exception.Message);
    }

    [Fact]
    public async Task SortStepProcessor_CanFollowTplReduceProcessor()
    {
        var reduceBlock = new ReduceStepProcessor(new ReduceStep
        {
            OutputField = "Total",
            InitialStateJson = "0",
            GroupByField = "Category",
            Worksheet = new WorkSheet
            {
                Cells = [new WorkCell(1, "Total", "State + Value(InputRecord.Amount)", string.Empty)]
            }
        }).CreateBlock(2, 2, CancellationToken.None);
        var sortBlock = CreateProcessor("Total").CreateBlock(2, 1, CancellationToken.None);
        reduceBlock.LinkTo(sortBlock, new DataflowLinkOptions { PropagateCompletion = true });
        var resultsTask = CollectResultsAsync(sortBlock);

        Assert.True(await reduceBlock.SendAsync(CreateRecord(("Category", "A"), ("Amount", 5))));
        Assert.True(await reduceBlock.SendAsync(CreateRecord(("Category", "B"), ("Amount", 1))));
        Assert.True(await reduceBlock.SendAsync(CreateRecord(("Category", "A"), ("Amount", 2))));
        Assert.True(await reduceBlock.SendAsync(CreateRecord(("Category", "B"), ("Amount", 3))));
        reduceBlock.Complete();

        var results = await resultsTask;
        Assert.Equal(new[] { "B", "A" }, results.Select(record => record["Category"]));
        Assert.Equal(new[] { 4d, 7d }, results.Select(record => Convert.ToDouble(record["Total"])));
        await sortBlock.Completion;
    }

    private static SortStepProcessor CreateProcessor(string field = "Rank", bool descending = false) =>
        new(new SortStep { Id = "sort", Field = field, Descending = descending });

    private static IntegrationRecord CreateRecord(params (string Name, object? Value)[] fields) =>
        new(fields.ToDictionary(field => field.Name, field => field.Value, StringComparer.OrdinalIgnoreCase));

    private static async Task<List<IntegrationRecord>> CollectResultsAsync(
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> block)
    {
        var results = new List<IntegrationRecord>();
        while (await block.OutputAvailableAsync())
            results.Add(await block.ReceiveAsync());
        return results;
    }
}