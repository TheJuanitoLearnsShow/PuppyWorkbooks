using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

/// <summary>Writes JSON output when disposed, including an empty array when no records were received.</summary>
public sealed class JsonOutputDataProvider : ExternalDataProvider
{
    public JsonOutputDataProvider(string path) : base(new JsonOutputProvider(path))
    {
    }

    public JsonOutputDataProvider(JsonOutputProviderOptions options) : base(new JsonOutputProvider(options))
    {
    }
}