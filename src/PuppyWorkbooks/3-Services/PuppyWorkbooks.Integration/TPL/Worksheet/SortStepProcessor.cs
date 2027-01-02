using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Engine.WorksheetSteps;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class SortStepProcessor
{
    private readonly SortStepRunner _sortStepRunner = new();
    private readonly SortStep _stepDefinition;
    private readonly TplDebugCollector? _debugCollector;

    public SortStepProcessor(SortStep stepDefinition, TplDebugCollector? debugCollector = null)
    {
        ArgumentNullException.ThrowIfNull(stepDefinition);

        _stepDefinition = stepDefinition;
        _debugCollector = debugCollector;
    }

    public IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfZero(maxDegreeOfParallelism);
        if (maxDegreeOfParallelism < DataflowBlockOptions.Unbounded)
            throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));

        if (boundedCapacity == 0 || boundedCapacity < DataflowBlockOptions.Unbounded)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity));

        var records = new List<PendingSortRecord>();
        var input = new ActionBlock<IntegrationRecord>(
            record => records.Add(new PendingSortRecord(record, null, record)),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = 1,
                BoundedCapacity = boundedCapacity,
                CancellationToken = cancellationToken
            });
        var output = new BufferBlock<IntegrationRecord>(
            new DataflowBlockOptions
            {
                BoundedCapacity = boundedCapacity,
                CancellationToken = cancellationToken
            });

        _ = SortRecordsAsync(input, output, records, cancellationToken);

        return DataflowBlock.Encapsulate(input, output);
    }

    private async Task SortRecordsAsync(
        ActionBlock<IntegrationRecord> input,
        BufferBlock<IntegrationRecord> output,
        List<PendingSortRecord> records,
        CancellationToken cancellationToken)
    {
        try
        {
            await input.Completion.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var pending in _sortStepRunner.ExecuteSortStep(_stepDefinition, records))
            {
                cancellationToken.ThrowIfCancellationRequested();
                _debugCollector?.AddStep(pending.Record,
                    IntegrationDebugger.InitializeSortDebugStep(_stepDefinition, true, pending.Record));
                if (!await output.SendAsync(pending.Record, cancellationToken).ConfigureAwait(false))
                    throw new InvalidOperationException("Sort output rejected a record.");
            }

            output.Complete();
        }
        catch (Exception exception)
        {
            if (!cancellationToken.IsCancellationRequested)
                ((IDataflowBlock)output).Fault(exception);
        }
    }
}