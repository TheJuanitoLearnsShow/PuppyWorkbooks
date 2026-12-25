using System.Xml.Serialization;

namespace PuppyWorkbooks.Integration.Models;

public abstract class ExternalProviderStep : IntegrationStep
{
    [XmlAttribute] public string MockCsvFilePath { get; set; } = string.Empty;

    [XmlIgnore] public string MockCsv { get; set; } = string.Empty;

    [XmlIgnore] public string MockData { get; set; } = string.Empty;

    [XmlIgnore]
    public Dictionary<string, MockDataSource> MockDataSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [XmlArray("MockDataSources")]
    [XmlArrayItem("MockData", typeof(MockDataSource))]
    public List<MockDataSource> MockDataSourcesList
    {
        get => MockDataSources.Values.ToList();
        set
        {
            if (value is null) return;
            foreach (var item in value)
            {
                var key = !string.IsNullOrWhiteSpace(item.Name)
                    ? item.Name
                    : !string.IsNullOrWhiteSpace(item.Key)
                        ? item.Key
                        : $"Mock_{MockDataSources.Count + 1}";
                MockDataSources[key] = item;
            }
        }
    }

    public bool ShouldSerializeMockCsvFilePath() => !string.IsNullOrWhiteSpace(MockCsvFilePath);
    public bool ShouldSerializeMockCsv() => !string.IsNullOrWhiteSpace(MockCsv);
    public bool ShouldSerializeMockData() => !string.IsNullOrWhiteSpace(MockData);
    public bool ShouldSerializeMockDataSourcesList() => MockDataSources.Count > 0;
}