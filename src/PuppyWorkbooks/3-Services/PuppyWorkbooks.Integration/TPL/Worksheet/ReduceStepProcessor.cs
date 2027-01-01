using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Engine.WorksheetSteps;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class ReduceStepProcessor
{
    private readonly ReduceStepRunner _reduceStepRunner = new();
    private readonly ReduceStep _stepDefinition;

    public ReduceStepProcessor(ReduceStep stepDefinition)
    {
        ArgumentNullException.ThrowIfNull(stepDefinition);

        _stepDefinition = stepDefinition;
    }

    public IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfZero(maxDegreeOfParallelism);
        if (maxDegreeOfParallelism < DataflowBlockOptions.Unbounded)
            throw new ArgumentOutOfRangeException(nameof(maxDegreeOfParallelism));

        var initialState = _stepDefinition.InitialState ??
                           ValueBinder.ParseInitialState(_stepDefinition.InitialStateJson);
        var partitionCount = maxDegreeOfParallelism == DataflowBlockOptions.Unbounded
            ? Environment.ProcessorCount
            : maxDegreeOfParallelism;

        return new PartitionedAggregateBlock<
            IntegrationRecord,
            string,
            ReduceState,
            IntegrationRecord>(
            keySelector: inputRecord => string.IsNullOrWhiteSpace(_stepDefinition.GroupByField)
                ? string.Empty
                : inputRecord.Values.TryGetValue(_stepDefinition.GroupByField, out var groupValue)
                    ? ValueBinder.FormatInputValue(groupValue)
                    : string.Empty,
            seed: async inputRecord =>
            {
                var (resultRecord, state, _) = await _reduceStepRunner.ExecuteReduceStep(
                    _stepDefinition, inputRecord, initialState, false, cancellationToken).ConfigureAwait(false);
                return new ReduceState(state, resultRecord);
            },
            accumulate: async (current, inputRecord) =>
            {
                var (resultRecord, state, _) = await _reduceStepRunner.ExecuteReduceStep(
                    _stepDefinition, inputRecord, current.State, false, cancellationToken).ConfigureAwait(false);
                return new ReduceState(state, resultRecord);
            },
            resultSelector: (_, state) => state.Record,
            partitionCount: partitionCount,
            boundedCapacity: boundedCapacity,
            cancellationToken: cancellationToken,
            comparer: StringComparer.OrdinalIgnoreCase
        ).Block;
    }

    private sealed record ReduceState(object? State, IntegrationRecord Record);
}