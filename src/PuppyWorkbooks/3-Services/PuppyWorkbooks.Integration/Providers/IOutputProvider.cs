using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public interface IOutputProvider : IExternalDataStep
{
    ValueTask<OutputStatus> WriteAsync(IntegrationRecord record, CancellationToken cancellationToken = default);

    async IAsyncEnumerable<IntegrationRecord> IExternalDataStep.IngestRowAsync(
        IntegrationRecord? input,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (input is null)
            yield break;

        var status = await WriteAsync(input, cancellationToken).ConfigureAwait(false);
        OutputStatusStorage.Set(this, status);
        yield return input;
    }
}