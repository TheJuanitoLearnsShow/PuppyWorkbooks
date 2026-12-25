using System.Xml.Serialization;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Models;

public sealed class SwitchStep : IntegrationStep
{
    [XmlElement("Branch")] public List<SwitchBranch> Branches { get; set; } = [];
}

public sealed class SwitchBranch
{
    /// Name of the worksheet cell whose value controls this branch.
    [XmlAttribute("WorkCell")]
    public string WorkCell { get; set; } = string.Empty;

    [XmlElement("Map", typeof(MapStep))]
    [XmlElement("Filter", typeof(FilterStep))]
    [XmlElement("Reduce", typeof(ReduceStep))]
    [XmlElement("Switch", typeof(SwitchStep))]
    [XmlElement("CsvInput", typeof(CsvInputStep))]
    [XmlElement("JsonInput", typeof(JsonInputStep))]
    [XmlElement("XmlInput", typeof(XmlInputStep))]
    [XmlElement("FileSystemInput", typeof(FileSystemInputStep))]
    [XmlElement("CsvOutput", typeof(CsvOutputStep))]
    [XmlElement("JsonOutput", typeof(JsonOutputStep))]
    [XmlElement("XmlOutput", typeof(XmlOutputStep))]
    [XmlElement("SqlProvider", typeof(SqlProviderStep))]
    [XmlElement("HttpProvider", typeof(HttpProviderStep))]
    [XmlElement("MemoryProvider", typeof(MemoryProviderStep))]
    public List<IntegrationStep> Steps { get; set; } = [];
}