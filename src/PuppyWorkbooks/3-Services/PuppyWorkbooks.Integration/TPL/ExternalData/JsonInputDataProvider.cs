using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class JsonInputDataProvider : ExternalDataProvider
{
    public JsonInputDataProvider(string jsonText, string? jsonPath = null)
        : base(new JsonInputProvider(jsonText, jsonPath), true)
    {
    }

    public JsonInputDataProvider(Func<Stream> streamFactory, string? jsonPath = null)
        : base(new JsonInputProvider(streamFactory, jsonPath), true)
    {
    }

    public JsonInputDataProvider(JsonInputProviderOptions options)
        : base(new JsonInputProvider(options), true)
    {
    }

    public static JsonInputDataProvider FromFile(string filePath, string? jsonPath = null) =>
        new(() => File.OpenRead(filePath), jsonPath);

    public static JsonInputDataProvider FromText(string jsonText, string? jsonPath = null) =>
        new(jsonText, jsonPath);
}