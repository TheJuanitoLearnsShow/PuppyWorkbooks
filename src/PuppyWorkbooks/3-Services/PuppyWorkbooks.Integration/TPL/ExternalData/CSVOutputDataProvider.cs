using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

/// <summary>
/// TPL adapter for <see cref="CsvOutputProvider"/> that writes records to a CSV file.
/// </summary>
/// <remarks>
/// Complete and drain the created block before disposing this provider.
/// </remarks>
public sealed class CSVOutputDataProvider : IAsyncDisposable
{
    private readonly CsvOutputProvider _outputProvider;
    private int _blockCreated;
    private int _disposed;

    public CSVOutputDataProvider(string path)
    {
        _outputProvider = new CsvOutputProvider(path);
    }

    public CSVOutputDataProvider(CsvOutputProviderOptions options)
    {
        _outputProvider = new CsvOutputProvider(options);
    }

    public TransformManyBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDegreeOfParallelism);
        if (boundedCapacity != DataflowBlockOptions.Unbounded && boundedCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity));
        if (Interlocked.Exchange(ref _blockCreated, 1) != 0)
            throw new InvalidOperationException("A block has already been created for this provider.");

        return new TransformManyBlock<IntegrationRecord, IntegrationRecord>(
            record => _outputProvider.IngestRowAsync(record, cancellationToken),
            new ExecutionDataflowBlockOptions
            {
                BoundedCapacity = boundedCapacity,
                CancellationToken = cancellationToken,
                EnsureOrdered = true,
                MaxDegreeOfParallelism = 1
            });
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            await _outputProvider.DisposeAsync().ConfigureAwait(false);
    }
}