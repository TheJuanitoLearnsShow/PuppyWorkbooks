using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class ReduceStepProcessor
{   
    private readonly ValueBinder _valueBinder = new ValueBinder();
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
        var initialState = _stepDefinition.InitialState ?? ValueBinder.ParseInitialState(_stepDefinition.InitialStateJson)
        return new PartitionedAggregateBlock<
            IntegrationRecord,
            string,
            object?,
            IntegrationRecord>(

            // Grouping key
            keySelector: inputRecord => _stepDefinition.GroupByField != null ? inputRecord.GetValueAsString(_stepDefinition.GroupByField) : "NoKeys",
            
            
            // Initial state
            seed: inputRecord => initialState,

            // Update local aggregate
            accumulate: (current, sale) =>
                current with
                {
                    Count = current.Count + 1,
                    Total = current.Total + sale.Amount
                },

            // Merge partial aggregates
            merge: (left, right) =>
                new SalesAggregate(
                    Count: left.Count + right.Count,
                    Total: left.Total + right.Total
                ),

            // Generate final output
            resultSelector: (category, state) =>
                new SalesSummary(
                    Category: category,
                    Count: state.Count,
                    Total: state.Total),

            partitionCount: Environment.ProcessorCount,

            boundedCapacity: 1000,

            cancellationToken: cts.Token,

            comparer: StringComparer.OrdinalIgnoreCase
        );
    }

    public async Task<IntegrationRecord> ExecuteMapStep(
        IntegrationRecord inputRecord,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(_stepDefinition.Worksheet, inputRecord, token);
        // var stepDebug = isDebug
        //     ? new IntegrationStepDebug
        //     {
        //         Id = _stepDefinition.Id,
        //         StepType = "Map",
        //         Cells = values
        //     }
        //     : null;
        return new IntegrationRecord(values);
    }
}

public sealed class PartitionedAggregateBlock<
    TInput,
    TKey,
    TState,
    TOutput>
    where TKey : notnull
{
    private readonly ActionBlock<TInput> _router;
    private readonly ActionBlock<TInput>[] _partitions;
    private readonly Dictionary<TKey, TState>[] _states;
    private readonly BufferBlock<TOutput> _output;

    private readonly CancellationToken _token;
    private readonly IEqualityComparer<TKey> _comparer;

    public IPropagatorBlock<TInput, TOutput> Block { get; }

    public Task Completion => Block.Completion;

    public PartitionedAggregateBlock(
        Func<TInput, TKey> keySelector,
        Func<TInput, TState> seed,
        Func<TState, TInput, TState> accumulate,
        Func<TState, TState, TState> merge,
        Func<TKey, TState, TOutput> resultSelector,
        int partitionCount = 0,
        int boundedCapacity = 1000,
        CancellationToken cancellationToken = default,
        IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(accumulate);
        ArgumentNullException.ThrowIfNull(merge);
        ArgumentNullException.ThrowIfNull(resultSelector);

        if (partitionCount == 0)
            partitionCount = Environment.ProcessorCount;

        if (partitionCount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(partitionCount));

        if (boundedCapacity < 1)
            throw new ArgumentOutOfRangeException(
                nameof(boundedCapacity));

        _token = cancellationToken;
        _comparer = comparer ?? EqualityComparer<TKey>.Default;

        _states = new Dictionary<TKey, TState>[partitionCount];
        _partitions = new ActionBlock<TInput>[partitionCount];

        // ======================================
        // CREATE PARTITIONS
        // ======================================

        for (int i = 0; i < partitionCount; i++)
        {
            var state = new Dictionary<TKey, TState>(_comparer);

            _states[i] = state;

            _partitions[i] = new ActionBlock<TInput>(
                item =>
                {
                    _token.ThrowIfCancellationRequested();

                    var key = keySelector(item);

                    if (state.TryGetValue(key, out var current))
                    {
                        state[key] = accumulate(current, item);
                    }
                    else
                    {
                        state[key] = seed(item);
                    }
                },
                new ExecutionDataflowBlockOptions
                {
                    MaxDegreeOfParallelism = 1,
                    BoundedCapacity = boundedCapacity,
                    CancellationToken = _token
                });
        }

        // ======================================
        // ROUTER
        // ======================================

        _router = new ActionBlock<TInput>(
            async item =>
            {
                _token.ThrowIfCancellationRequested();

                var key = keySelector(item);

                int hash = _comparer.GetHashCode(key);

                int partitionIndex =
                    (int)((uint)hash % (uint)_partitions.Length);

                bool accepted = await _partitions[partitionIndex]
                    .SendAsync(item, _token)
                    .ConfigureAwait(false);

                if (!accepted)
                {
                    throw new InvalidOperationException(
                        $"Partition {partitionIndex} rejected a record.");
                }
            },
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = 1,
                BoundedCapacity = boundedCapacity,
                CancellationToken = _token
            });

        // ======================================
        // OUTPUT
        // ======================================

        _output = new BufferBlock<TOutput>(
            new DataflowBlockOptions
            {
                BoundedCapacity = boundedCapacity,
                CancellationToken = _token
            });

        Block = DataflowBlock.Encapsulate(
            _router,
            _output);

        // Coordinate partition completion,
        // global merge, and output emission.
        _ = CompleteAggregationAsync(
            merge,
            resultSelector);
    }

    // ======================================
    // COMPLETION AND GLOBAL MERGE
    // ======================================

    private async Task CompleteAggregationAsync(
        Func<TState, TState, TState> merge,
        Func<TKey, TState, TOutput> resultSelector)
    {
        try
        {
            // Wait for all records to be routed.
            await _router.Completion.ConfigureAwait(false);

            // No more records will be sent.
            foreach (var partition in _partitions)
            {
                partition.Complete();
            }

            // Wait for every partition to finish.
            await Task.WhenAll(
                _partitions.Select(p => p.Completion)
            ).ConfigureAwait(false);

            _token.ThrowIfCancellationRequested();

            // ==================================
            // GLOBAL MERGE
            // ==================================

            var global = new Dictionary<TKey, TState>(_comparer);

            foreach (var partitionState in _states)
            {
                foreach (var entry in partitionState)
                {
                    _token.ThrowIfCancellationRequested();

                    if (global.TryGetValue(
                            entry.Key,
                            out var current))
                    {
                        global[entry.Key] = merge(
                            current,
                            entry.Value);
                    }
                    else
                    {
                        global[entry.Key] = entry.Value;
                    }
                }
            }

            // ==================================
            // EMIT FINAL RESULTS
            // ==================================

            foreach (var entry in global)
            {
                _token.ThrowIfCancellationRequested();

                var result = resultSelector(
                    entry.Key,
                    entry.Value);

                bool accepted = await _output.SendAsync(
                    result,
                    _token
                ).ConfigureAwait(false);

                if (!accepted)
                {
                    throw new InvalidOperationException(
                        "Aggregation output rejected a result.");
                }
            }

            _output.Complete();
        }
        catch (Exception ex)
        {
            // Stop accepting new work and release workers.
            foreach (var partition in _partitions)
            {
                ((IDataflowBlock)partition).Fault(ex);
            }

            ((IDataflowBlock)_output).Fault(ex);
        }
    }
}