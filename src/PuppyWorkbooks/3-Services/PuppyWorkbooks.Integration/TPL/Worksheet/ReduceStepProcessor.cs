using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Engine.WorksheetSteps;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class ReduceStepProcessor
{
    private readonly ReduceStepRunner _reduceStepRunner = new();
    private readonly ReduceStep _stepDefinition;
    private readonly TplDebugCollector? _debugCollector;

    /// <param name="stepDefinition">The reduce step to execute.</param>
    /// <param name="debugCollector">
    ///     Optional debug collector. Every consumed record receives a reduce debug entry; the debug row of the last
    ///     record of each group continues with the emitted group record, and the other rows are completed.
    /// </param>
    public ReduceStepProcessor(ReduceStep stepDefinition, TplDebugCollector? debugCollector = null)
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
                var (resultRecord, state, stepDebug) = await _reduceStepRunner.ExecuteReduceStep(
                        _stepDefinition, inputRecord, initialState, _debugCollector is not null, cancellationToken)
                    .ConfigureAwait(false);
                _debugCollector?.AddStep(inputRecord, stepDebug);
                return new ReduceState(state, resultRecord, inputRecord);
            },
            accumulate: async (current, inputRecord) =>
            {
                var (resultRecord, state, stepDebug) = await _reduceStepRunner.ExecuteReduceStep(
                        _stepDefinition, inputRecord, current.State, _debugCollector is not null, cancellationToken)
                    .ConfigureAwait(false);
                if (_debugCollector is not null)
                {
                    _debugCollector.AddStep(inputRecord, stepDebug);
                    _debugCollector.Complete(current.Input);
                }

                return new ReduceState(state, resultRecord, inputRecord);
            },
            (_, state) =>
            {
                _debugCollector?.Transfer(state.Input, state.Record);
                return state.Record;
            },
            partitionCount: partitionCount,
            boundedCapacity: boundedCapacity,
            cancellationToken: cancellationToken,
            comparer: StringComparer.OrdinalIgnoreCase
        ).Block;
    }

    private sealed record ReduceState(object? State, IntegrationRecord Record, IntegrationRecord Input);
}