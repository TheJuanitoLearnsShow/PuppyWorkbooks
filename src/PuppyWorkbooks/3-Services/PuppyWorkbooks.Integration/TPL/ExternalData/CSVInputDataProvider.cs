using System.Globalization;
using System.Threading.Tasks.Dataflow;
using CsvHelper;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public class CSVInputDataProvider
{
    private readonly Func<TextReader> _readerFactory;

    public CSVInputDataProvider(Func<TextReader> readerFactory)
    {
        _readerFactory = readerFactory;
    }
    public TransformManyBlock<IntegrationRecord,IntegrationRecord> CreateBlock(
        
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        return new TransformManyBlock<IntegrationRecord,IntegrationRecord>(
            inputRecord => ReadAsync(inputRecord, cancellationToken),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = maxDegreeOfParallelism,
                BoundedCapacity = boundedCapacity
            });
    }
    
    public async IAsyncEnumerable<IntegrationRecord> ReadAsync(IntegrationRecord? input = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = _readerFactory();
        using var csv = new CsvReader(reader, CultureInfo.InvariantCulture);
        
        if (!await csv.ReadAsync()) yield break;
        csv.ReadHeader();
        while (await csv.ReadAsync())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            foreach (var header in csv.HeaderRecord ?? []) values[header] = csv.GetField(header);
            yield return new IntegrationRecord(values);
        }
    }
}