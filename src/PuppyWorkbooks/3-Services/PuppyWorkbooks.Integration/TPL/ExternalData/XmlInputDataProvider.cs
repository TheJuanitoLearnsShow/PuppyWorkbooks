using System.Text;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.TPL.ExternalData;

public sealed class XmlInputDataProvider : ExternalDataProvider
{
    public XmlInputDataProvider(string filePath, string? itemElement = null)
        : base(new XmlInputProvider(filePath, itemElement), true)
    {
    }

    public XmlInputDataProvider(Func<Stream> streamFactory, string? itemElement = null)
        : base(new XmlInputProvider(streamFactory, itemElement), true)
    {
    }

    public XmlInputDataProvider(XmlInputProviderOptions options)
        : base(new XmlInputProvider(options), true)
    {
    }

    public static XmlInputDataProvider FromText(string xmlText, string? itemElement = null) =>
        new(() => new MemoryStream(Encoding.UTF8.GetBytes(xmlText)), itemElement);
}