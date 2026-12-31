using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

/// <summary>Adapts an external data provider to a single ordered dataflow block.</summary>
/// <remarks>Complete and drain the block before disposing the provider. Output status is the most recent status reported by the underlying provider.</remarks>
public abstract class ExternalDataProvider : IAsyncDisposable
{
    private readonly IExternalDataStep _provider;
    private readonly bool _allowParallelism;
    private int _blockCreated;
    private int _disposed;

    protected ExternalDataProvider(IExternalDataStep provider, bool allowParallelism = false)
    {
        _provider = provider;
        _allowParallelism = allowParallelism;
    }

    public OutputStatus? LastOutputStatus => _provider.LastOutputStatus;

    public TransformManyBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity, int maxDegreeOfParallelism, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDegreeOfParallelism);
        if (boundedCapacity != DataflowBlockOptions.Unbounded && boundedCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity));
        if (Interlocked.Exchange(ref _blockCreated, 1) != 0)
            throw new InvalidOperationException("A block has already been created for this provider.");

        return new TransformManyBlock<IntegrationRecord, IntegrationRecord>(
            record => _provider.IngestRowAsync(record, cancellationToken),
            new ExecutionDataflowBlockOptions
            {
                BoundedCapacity = boundedCapacity,
                CancellationToken = cancellationToken,
                EnsureOrdered = true,
                MaxDegreeOfParallelism = _allowParallelism ? maxDegreeOfParallelism : 1
            });
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            await _provider.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}