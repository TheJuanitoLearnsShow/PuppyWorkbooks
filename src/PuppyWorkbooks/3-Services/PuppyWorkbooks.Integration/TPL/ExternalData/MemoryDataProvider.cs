using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class MemoryDataProvider : ExternalDataProvider
{
    public MemoryDataProvider(object? data = null, Action<IntegrationRecord>? action = null)
        : base(new MemoryProvider(data, action))
    {
    }
}