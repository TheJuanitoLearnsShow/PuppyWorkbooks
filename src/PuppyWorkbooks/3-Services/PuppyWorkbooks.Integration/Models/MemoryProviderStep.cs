using System.Xml.Serialization;

namespace PuppyWorkbooks.Integration.Models;

public sealed class MemoryProviderStep : ExternalProviderStep
{
    [XmlIgnore] public object? Data { get; set; }
    [XmlIgnore] public Action<IntegrationRecord>? Action { get; set; }
}