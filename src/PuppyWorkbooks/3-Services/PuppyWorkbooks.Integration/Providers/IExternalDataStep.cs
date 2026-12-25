using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Providers;

public interface IExternalDataStep : IAsyncDisposable
{
    IAsyncEnumerable<IntegrationRecord> IngestRowAsync(IntegrationRecord? input = null, CancellationToken cancellationToken = default);
}