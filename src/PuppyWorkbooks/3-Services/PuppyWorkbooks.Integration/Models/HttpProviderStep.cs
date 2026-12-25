using System.Xml.Serialization;

namespace PuppyWorkbooks.Integration.Models;

public sealed class HttpProviderStep : ExternalProviderStep
{
    [XmlAttribute] public string HttpConfiguration { get; set; } = string.Empty;
    [XmlAttribute] public string Endpoint { get; set; } = string.Empty;
    [XmlAttribute] public string EndpointFromField { get; set; } = string.Empty;
    [XmlAttribute] public string HttpMethod { get; set; } = string.Empty;
    [XmlAttribute] public string JsonPath { get; set; } = "$";
    [XmlAttribute] public string JsonPathFromField { get; set; } = string.Empty;
    [XmlAttribute] public HttpPayloadFormat PayloadFormat { get; set; } = HttpPayloadFormat.Json;
    [XmlIgnore] public HttpProviderSettings? ResolvedHttpConfiguration { get; set; }

    public bool ShouldSerializeHttpConfiguration() => !string.IsNullOrWhiteSpace(HttpConfiguration);
    public bool ShouldSerializeEndpoint() => !string.IsNullOrWhiteSpace(Endpoint);
    public bool ShouldSerializeEndpointFromField() => !string.IsNullOrWhiteSpace(EndpointFromField);
    public bool ShouldSerializeHttpMethod() => !string.IsNullOrWhiteSpace(HttpMethod);
    public bool ShouldSerializeJsonPath() => !string.IsNullOrWhiteSpace(JsonPath);
    public bool ShouldSerializeJsonPathFromField() => !string.IsNullOrWhiteSpace(JsonPathFromField);
    public bool ShouldSerializePayloadFormat() => true;
}