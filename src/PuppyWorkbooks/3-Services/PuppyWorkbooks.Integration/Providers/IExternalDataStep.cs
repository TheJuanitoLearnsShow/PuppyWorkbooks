using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public interface IExternalDataStep : IAsyncDisposable
{
    IAsyncEnumerable<IntegrationRecord> IngestRowAsync(IntegrationRecord? input = null, CancellationToken cancellationToken = default);

    OutputStatus? LastOutputStatus => OutputStatusStorage.Get(this);
}