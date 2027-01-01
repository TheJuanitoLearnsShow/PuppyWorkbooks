using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

/// <summary>Writes XML output when disposed, including an empty root when no records were received.</summary>
public sealed class XmlOutputDataProvider : ExternalDataProvider
{
    public XmlOutputDataProvider(string path, string? rootElement = null, string? recordElement = null)
        : base(new XmlOutputProvider(path, rootElement, recordElement))
    {
    }

    public XmlOutputDataProvider(XmlOutputProviderOptions options) : base(new XmlOutputProvider(options))
    {
    }
}