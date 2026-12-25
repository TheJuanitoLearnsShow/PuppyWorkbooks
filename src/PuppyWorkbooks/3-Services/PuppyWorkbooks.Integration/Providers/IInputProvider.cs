using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Providers;

public interface IInputProvider : IExternalDataStep
{
    IAsyncEnumerable<IntegrationRecord> ReadAsync(IntegrationRecord? input = null, CancellationToken cancellationToken = default);

    async IAsyncEnumerable<IntegrationRecord> IExternalDataStep.IngestRowAsync(
        IntegrationRecord? input,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var record in ReadAsync(input, cancellationToken).ConfigureAwait(false))
            yield return record;
    }
}