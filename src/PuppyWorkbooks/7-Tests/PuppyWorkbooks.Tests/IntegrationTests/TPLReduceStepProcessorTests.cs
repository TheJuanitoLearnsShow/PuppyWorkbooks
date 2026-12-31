using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Engine.WorksheetSteps;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.TPL.Worksheet;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class TPLReduceStepProcessorTests
{
    
    [Fact]
    public async Task ReduceStepRunner_NoOutputField()
    {
        var step = new ReduceStep
        {
            InitialStateJson = "{\"Sum\":0}",
            Worksheet = CreateWorksheet("Sum", "State.Sum + Value(InputRecord.Amount)")
        };
        var runner = new ReduceStepRunner();
        var initialState = ValueBinder.ParseInitialState(step.InitialStateJson);
        var (_, state, _) = await runner.ExecuteReduceStep(step, CreateRecord(("Amount", 1)), initialState,
            false, CancellationToken.None);
        Assert.IsAssignableFrom<IDictionary<string, object?>>(state);
        var (result, _, _) = await runner.ExecuteReduceStep(step, CreateRecord(("Amount", 2)), state,
            false, CancellationToken.None);

        Assert.Equal(3d, Convert.ToDouble(result["Sum"]));
    }
    
    [Fact]
    public async Task ReduceStepRunner_PreservesRecordStateBetweenRows()
    {
        var step = new ReduceStep
        {
            OutputField = "NextState",
            InitialStateJson = "{\"Sum\":0}",
            Worksheet = CreateWorksheet("NextState", "{Sum: State.Sum + Value(InputRecord.Amount)}")
        };
        var runner = new ReduceStepRunner();
        var initialState = ValueBinder.ParseInitialState(step.InitialStateJson);
        var (_, state, _) = await runner.ExecuteReduceStep(step, CreateRecord(("Amount", 1)), initialState,
            false, CancellationToken.None);
        Assert.IsAssignableFrom<IDictionary<string, object?>>(state);
        var (result, _, _) = await runner.ExecuteReduceStep(step, CreateRecord(("Amount", 2)), state,
            false, CancellationToken.None);

        Assert.Equal(3d, Convert.ToDouble(result["Sum"]));
    }

    [Fact]
    public async Task ReduceStepProcessor_ReducesScalarStateAndUsesOutputFieldFallback()
    {
        var processor = new ReduceStepProcessor(new ReduceStep
        {
            OutputField = "Total",
            InitialStateJson = "0",
            Worksheet = CreateWorksheet("CalculatedTotal", "State + Value(InputRecord.Amount)")
        });
        var block = processor.CreateBlock(-1, 2, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);

        Assert.True(await block.SendAsync(CreateRecord(("Amount", 2))));
        Assert.True(await block.SendAsync(CreateRecord(("Amount", 3))));
        block.Complete();

        var results = await resultsTask;
        await block.Completion;

        var result = Assert.Single(results);
        Assert.Equal(5d, Convert.ToDouble(result["Total"]));
    }

    [Fact]
    public async Task ReduceStepProcessor_ReducesObjectStateIndependentlyPerCaseInsensitiveGroup()
    {
        var processor = new ReduceStepProcessor(new ReduceStep
        {
            GroupByField = "Category",
            OutputField = "NextState",
            InitialStateJson = "{\"Sum\":0}",
            Worksheet = CreateWorksheet("NextState", "{Sum: State.Sum + Value(InputRecord.Amount)}")
        });
        var block = processor.CreateBlock(1, 2, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);

        Assert.True(await block.SendAsync(CreateRecord(("Category", "A"), ("Amount", 1))));
        Assert.True(await block.SendAsync(CreateRecord(("Category", "B"), ("Amount", 10))));
        Assert.True(await block.SendAsync(CreateRecord(("Category", "a"), ("Amount", 2))));
        block.Complete();

        var results = await resultsTask;
        await block.Completion;

        Assert.Equal(2, results.Count);
        var groupA = Assert.Single(results, record => Equals(record["Category"], "a"));
        var groupB = Assert.Single(results, record => Equals(record["Category"], "B"));
        Assert.Equal(3d, Convert.ToDouble(groupA["Sum"]));
        Assert.Equal(10d, Convert.ToDouble(groupB["Sum"]));
    }

    [Fact]
    public async Task ReduceStepProcessor_PreservesInputOrderWithinGroupAndTreatsMissingAndNullKeysAsOneGroup()
    {
        var processor = new ReduceStepProcessor(new ReduceStep
        {
            GroupByField = "Category",
            OutputField = "Encoded",
            InitialStateJson = "0",
            Worksheet = CreateWorksheet("Result", "State * 10 + Value(InputRecord.Value)")
        });
        var block = processor.CreateBlock(2, 3, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);

        Assert.True(await block.SendAsync(CreateRecord(("Value", 1))));
        Assert.True(await block.SendAsync(CreateRecord(("Category", null), ("Value", 2))));
        Assert.True(await block.SendAsync(CreateRecord(("Value", 3))));
        block.Complete();

        var results = await resultsTask;
        await block.Completion;

        var result = Assert.Single(results);
        Assert.Equal(123d, Convert.ToDouble(result["Encoded"]));
        Assert.Null(result["Category"]);
    }

    [Fact]
    public async Task ReduceStepProcessor_CancellationCancelsBlockCompletion()
    {
        using var cancellation = new CancellationTokenSource();
        var processor = new ReduceStepProcessor(new ReduceStep
        {
            InitialStateJson = "0",
            Worksheet = CreateWorksheet("Total", "State + Value(InputRecord.Value)")
        });
        var block = processor.CreateBlock(1, 2, cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => block.Completion);
    }

    [Fact]
    public async Task ReduceStepProcessor_EmitsNoRecordsForEmptyInput()
    {
        var block = new ReduceStepProcessor(new ReduceStep()).CreateBlock(1, 1, CancellationToken.None);
        block.Complete();

        Assert.False(await block.OutputAvailableAsync());
        await block.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ReduceStepProcessor_UsesNamedOutputCellRatherThanLastCell()
    {
        var worksheet = CreateWorksheet("Total", "State + Value(InputRecord.Amount)");
        worksheet.Cells.Add(new WorkCell(2, "Unused", "999", ""));
        var block = new ReduceStepProcessor(new ReduceStep
        {
            OutputField = "Total",
            InitialStateJson = "0",
            Worksheet = worksheet
        }).CreateBlock(1, 1, CancellationToken.None);
        var resultsTask = CollectResultsAsync(block);
        Assert.True(await block.SendAsync(CreateRecord(("Amount", 2))));
        Assert.True(await block.SendAsync(CreateRecord(("Amount", 3))));
        block.Complete();

        var result = Assert.Single(await resultsTask);
        Assert.Equal(5d, Convert.ToDouble(result["Total"]));
        await block.Completion;
    }

    [Fact]
    public async Task PartitionedAggregateBlock_SupportsSynchronousConstructor()
    {
        var aggregate = new PartitionedAggregateBlock<int, int, int, int>(
            value => value % 2, value => value, (sum, value) => sum + value,
            (left, right) => left + right, (_, sum) => sum, partitionCount: 2);
        Assert.True(await aggregate.Block.SendAsync(1));
        Assert.True(await aggregate.Block.SendAsync(2));
        Assert.True(await aggregate.Block.SendAsync(3));
        aggregate.Block.Complete();

        var results = new List<int>();
        while (await aggregate.Block.OutputAvailableAsync())
            results.Add(await aggregate.Block.ReceiveAsync());
        await aggregate.Completion;
        Assert.Equal(new[] { 2, 4 }, results.Order());
    }

    [Fact]
    public async Task ReduceStepProcessor_FaultsWhenWorksheetIsMissingWhileInputIsOpen()
    {
        var processor = new ReduceStepProcessor(new ReduceStep
        {
            InitialStateJson = "0"
        });
        var block = processor.CreateBlock(1, 2, CancellationToken.None);

        Assert.True(await block.SendAsync(CreateRecord(("Value", 1))));
        var completion = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await block.Completion.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal("A worksheet is required for this step.", completion.Message);
    }

    private static WorkSheet CreateWorksheet(string cellName, string formula) => new()
    {
        Name = "Reduce",
        Variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["State"] = "0"
        },
        Cells = [new WorkCell(1, cellName, formula, cellName)]
    };

    private static IntegrationRecord CreateRecord(params (string Name, object? Value)[] fields)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in fields)
            values[name] = value;
        return new IntegrationRecord(values);
    }

    private static async Task<List<IntegrationRecord>> CollectResultsAsync(
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> block)
    {
        var results = new List<IntegrationRecord>();
        while (await DataflowBlock.OutputAvailableAsync(block))
            results.Add(await DataflowBlock.ReceiveAsync(block));
        return results;
    }
}
