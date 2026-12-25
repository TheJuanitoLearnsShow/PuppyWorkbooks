using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class MockOutputProvider : IOutputProvider
{
    public ValueTask<OutputStatus> WriteAsync(IntegrationRecord record, CancellationToken cancellationToken = default)
    {
        var status = OutputStatus.Success("Record ignored (mock)", 0);
        OutputStatusStorage.Set(this, status);
        return ValueTask.FromResult(status);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
