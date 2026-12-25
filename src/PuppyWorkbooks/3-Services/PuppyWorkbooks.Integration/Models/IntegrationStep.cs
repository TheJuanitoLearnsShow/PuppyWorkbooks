using System.Xml.Serialization;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Models;

[XmlInclude(typeof(MapStep)), XmlInclude(typeof(FilterStep)), XmlInclude(typeof(ReduceStep)),
 XmlInclude(typeof(SortStep)),
 XmlInclude(typeof(SwitchStep)), XmlInclude(typeof(RunIntegrationStep)),
 XmlInclude(typeof(InputStep)), XmlInclude(typeof(OutputStep)),
 XmlInclude(typeof(CsvInputStep)), XmlInclude(typeof(JsonInputStep)), XmlInclude(typeof(XmlInputStep)),
 XmlInclude(typeof(FileSystemInputStep)), XmlInclude(typeof(ServiceBusInputStep)),
 XmlInclude(typeof(CsvOutputStep)), XmlInclude(typeof(JsonOutputStep)), XmlInclude(typeof(XmlOutputStep)),
 XmlInclude(typeof(CsvInputProviderOptions)), XmlInclude(typeof(JsonInputProviderOptions)),
 XmlInclude(typeof(XmlInputProviderOptions)), XmlInclude(typeof(FileSystemInputProviderOptions)),
 XmlInclude(typeof(ServiceBusInputProviderOptions)),
 XmlInclude(typeof(CsvOutputProviderOptions)), XmlInclude(typeof(JsonOutputProviderOptions)),
 XmlInclude(typeof(XmlOutputProviderOptions)),
 XmlInclude(typeof(SqlProviderStep)), XmlInclude(typeof(HttpProviderStep)), XmlInclude(typeof(MemoryProviderStep))]
public abstract class IntegrationStep
{
    [XmlAttribute] public string Id { get; set; } = string.Empty;
    [XmlElement("Worksheet")] public WorkSheet? Worksheet { get; set; }
    [XmlElement("TelemetryOptions")] public TelemetryOptions? TelemetryOptions { get; set; }

    // Populated by IntegrationXmlSerializer when the worksheet is loaded from
    // another XML file. It is intentionally not serialized as part of the
    // integration model.
    [XmlIgnore] public string? WorksheetPath { get; set; }
}

public sealed class TelemetryOptions
{
    [XmlElement("Field")] public List<string> FieldNames { get; set; } = [];
}