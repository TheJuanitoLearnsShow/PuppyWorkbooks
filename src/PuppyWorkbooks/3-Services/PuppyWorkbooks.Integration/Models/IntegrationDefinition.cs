using System.Xml.Serialization;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Models;

[XmlRoot("Integration")]
public sealed class IntegrationDefinition
{
    [XmlAttribute] public string Name { get; set; } = string.Empty;
    [XmlElement("TelemetryOptions")] public TelemetryOptions? TelemetryOptions { get; set; }
    [XmlArray("HttpConfigurations")]
    [XmlArrayItem("HttpConfiguration")]
    public List<HttpProviderSettings> HttpConfigurations { get; set; } = [];
    [XmlArray("Steps")]
    [XmlArrayItem("Map", typeof(MapStep))]
    [XmlArrayItem("Filter", typeof(FilterStep))]
    [XmlArrayItem("Reduce", typeof(ReduceStep))]
    [XmlArrayItem("Sort", typeof(SortStep))]
    [XmlArrayItem("Switch", typeof(SwitchStep))]
    [XmlArrayItem("RunIntegration", typeof(RunIntegrationStep))]
    [XmlArrayItem("CsvInput", typeof(CsvInputStep))]
    [XmlArrayItem("JsonInput", typeof(JsonInputStep))]
    [XmlArrayItem("XmlInput", typeof(XmlInputStep))]
    [XmlArrayItem("FileSystemInput", typeof(FileSystemInputStep))]
    [XmlArrayItem("ServiceBusInput", typeof(ServiceBusInputStep))]
    [XmlArrayItem("IOInput", typeof(InputStep))]
    [XmlArrayItem("CsvOutput", typeof(CsvOutputStep))]
    [XmlArrayItem("JsonOutput", typeof(JsonOutputStep))]
    [XmlArrayItem("XmlOutput", typeof(XmlOutputStep))]
    [XmlArrayItem("IOOutput", typeof(OutputStep))]
    [XmlArrayItem("SqlProvider", typeof(SqlProviderStep))]
    [XmlArrayItem("HttpProvider", typeof(HttpProviderStep))]
    [XmlArrayItem("MemoryProvider", typeof(MemoryProviderStep))]
    public List<IntegrationStep> Steps { get; set; } = [];

    [XmlIgnore] public string? SourceDirectory { get; set; }

    [XmlElement("SecretManager")]
    public SecretManagerConfiguration? SecretManager { get; set; }
}

public sealed class SecretManagerConfiguration
{
    [XmlElement("WindowsCredentialsSecret", typeof(WindowsCredentialsSecret))]
    [XmlElement("KeyVaultCredential", typeof(KeyVaultCredential))]
    [XmlElement("EnvSecret", typeof(EnvSecret))]
    public List<SecretDefinition> Secrets { get; set; } = [];
}

public abstract class SecretDefinition
{
    [XmlAttribute] public string SecretName { get; set; } = string.Empty;
}

public sealed class WindowsCredentialsSecret : SecretDefinition
{
    [XmlAttribute] public string CredentialTargetName { get; set; } = string.Empty;
    [XmlAttribute] public string UsernameToSecretName { get; set; } = string.Empty;
    [XmlAttribute] public string PasswordToSecretName { get; set; } = string.Empty;
}

public sealed class KeyVaultCredential : SecretDefinition
{
    [XmlAttribute] public string KeyVaultURI { get; set; } = string.Empty;
}

public sealed class EnvSecret : SecretDefinition
{
    [XmlAttribute] public string EnvVarName { get; set; } = string.Empty;
}