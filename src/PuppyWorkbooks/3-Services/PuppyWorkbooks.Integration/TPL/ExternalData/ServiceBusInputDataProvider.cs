using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class ServiceBusInputDataProvider : ExternalDataProvider
{
    public ServiceBusInputDataProvider(string connectionString, string topicName, string subscriptionName)
        : base(new ServiceBusInputProvider(connectionString, topicName, subscriptionName))
    {
    }

    public ServiceBusInputDataProvider(ServiceBusInputProviderOptions options)
        : base(new ServiceBusInputProvider(options))
    {
    }
}