using System.Threading.Tasks.Dataflow;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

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
        : this(keySelector, WrapSeed(seed), WrapAccumulate(accumulate),
            ValidateMerge(merge, resultSelector), partitionCount, boundedCapacity, cancellationToken, comparer)
    {
    }

    public PartitionedAggregateBlock(
        Func<TInput, TKey> keySelector,
        Func<TInput, Task<TState>> seed,
        Func<TState, TInput, Task<TState>> accumulate,
        Func<TKey, TState, TOutput> resultSelector,
        int partitionCount = 0,
        int boundedCapacity = 1000,
        CancellationToken cancellationToken = default,
        IEqualityComparer<TKey>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(accumulate);
        ArgumentNullException.ThrowIfNull(resultSelector);

        if (partitionCount == 0)
            partitionCount = Environment.ProcessorCount;

        if (partitionCount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(partitionCount));

        if (boundedCapacity == 0 || boundedCapacity < DataflowBlockOptions.Unbounded)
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
                async item =>
                {
                    _token.ThrowIfCancellationRequested();

                    var key = keySelector(item);

                    if (state.TryGetValue(key, out var current))
                    {
                        state[key] = await accumulate(current, item).ConfigureAwait(false);
                    }
                    else
                    {
                        state[key] = await seed(item).ConfigureAwait(false);
                    }
                },
                new ExecutionDataflowBlockOptions
                {
                    MaxDegreeOfParallelism = 1,
                    BoundedCapacity = boundedCapacity,
                    CancellationToken = _token
                });
        }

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

        foreach (var partition in _partitions)
        {
            _ = partition.Completion.ContinueWith(
                task =>
                {
                    if (task.IsFaulted)
                    {
                        ((IDataflowBlock)_router).Fault(task.Exception!.InnerException ?? task.Exception);
                    }
                    else if (task.IsCanceled && !_token.IsCancellationRequested)
                    {
                        ((IDataflowBlock)_router).Fault(new TaskCanceledException("An aggregate partition was canceled."));
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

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

        // Coordinate partition completion and output emission.
        _ = CompleteAggregationAsync(resultSelector);
    }

    private static Func<TInput, Task<TState>> WrapSeed(Func<TInput, TState> seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        return input => Task.FromResult(seed(input));
    }

    private static Func<TState, TInput, Task<TState>> WrapAccumulate(Func<TState, TInput, TState> accumulate)
    {
        ArgumentNullException.ThrowIfNull(accumulate);
        return (state, input) => Task.FromResult(accumulate(state, input));
    }

    private static Func<TKey, TState, TOutput> ValidateMerge(
        Func<TState, TState, TState> merge, Func<TKey, TState, TOutput> resultSelector)
    {
        // Equal keys always share a partition; merge remains for constructor compatibility.
        ArgumentNullException.ThrowIfNull(merge);
        return resultSelector;
    }

    private async Task CompleteAggregationAsync(Func<TKey, TState, TOutput> resultSelector)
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
            // EMIT FINAL RESULTS
            // ==================================

            foreach (var partitionState in _states)
            {
                foreach (var entry in partitionState)
                {
                    _token.ThrowIfCancellationRequested();

                    var result = resultSelector(entry.Key, entry.Value);

                    bool accepted = await _output.SendAsync(result, _token).ConfigureAwait(false);
                    if (!accepted)
                        throw new InvalidOperationException("Aggregation output rejected a result.");
                }
            }

            _output.Complete();
        }
        catch (Exception ex)
        {
            foreach (var partition in _partitions)
            {
                ((IDataflowBlock)partition).Fault(ex);
            }

            ((IDataflowBlock)_output).Fault(ex);
        }
    }
}