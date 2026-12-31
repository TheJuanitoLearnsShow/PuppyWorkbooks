using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class HttpDataProvider : ExternalDataProvider
{
    public HttpDataProvider(HttpProviderSettings settings, string endpoint, string method, string jsonPath = "$",
        HttpPayloadFormat payloadFormat = HttpPayloadFormat.Json, IHttpClientFactory? httpClientFactory = null)
        : base(new HttpProvider(settings, endpoint, method, jsonPath, payloadFormat, httpClientFactory))
    {
    }
}