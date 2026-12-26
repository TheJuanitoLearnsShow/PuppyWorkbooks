using System.Xml.Serialization;

namespace PuppyWorkbooks.Integration.Models;

public sealed class SortStep : IntegrationStep
{
    [XmlAttribute] public string Field { get; set; } = string.Empty;
    [XmlAttribute] public bool Descending { get; set; }
}