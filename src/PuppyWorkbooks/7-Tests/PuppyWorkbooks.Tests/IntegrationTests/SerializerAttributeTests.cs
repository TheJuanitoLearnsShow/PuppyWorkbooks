using System.Xml.Linq;
using PuppyWorkbooks.Integration;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Input;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class SerializerAttributeTests
{
    [Theory]
    [InlineData("Path")]
    [InlineData("File")]
    [InlineData("Filename")]
    [InlineData("FileName")]
    public void WorksheetPathAliases_AreNotInterpretedAtAnyStepDepth(string attribute)
    {
        var xml = $"""
                   <Integration><Steps>
                     <Map><Worksheet {attribute}="missing.xml" /></Map>
                     <Switch><Branch><Map><Worksheet {attribute}="missing.xml" /></Map></Branch></Switch>
                   </Steps></Integration>
                   """;

        var definition = new IntegrationXmlSerializer().Deserialize(xml);
        var map = Assert.IsType<MapStep>(definition.Steps[0]);
        var switchStep = Assert.IsType<SwitchStep>(definition.Steps[1]);
        var nestedMap = Assert.IsType<MapStep>(Assert.Single(Assert.Single(switchStep.Branches).Steps));

        Assert.Null(map.WorksheetPath);
        Assert.Null(nestedMap.WorksheetPath);
    }

    [Fact]
    public void WorksheetFilePath_LoadsAtTopLevelAndInsideSwitch()
    {
        const string xml = """
                           <Integration><Steps>
                             <Map><Worksheet FilePath="Map.xml" /></Map>
                             <Switch><Branch><Map><Worksheet FilePath="Map.xml" /></Map></Branch></Switch>
                           </Steps></Integration>
                           """;
        var directory = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration");

        var definition = new IntegrationXmlSerializer().Deserialize(xml, directory);
        var map = Assert.IsType<MapStep>(definition.Steps[0]);
        var switchStep = Assert.IsType<SwitchStep>(definition.Steps[1]);
        var nestedMap = Assert.IsType<MapStep>(Assert.Single(Assert.Single(switchStep.Branches).Steps));

        Assert.Equal(Path.Combine(directory, "Map.xml"), map.WorksheetPath);
        Assert.Equal("Name", map.Worksheet!.Cells[0].Name);
        Assert.Equal(map.WorksheetPath, nestedMap.WorksheetPath);
        Assert.Equal("Name", nestedMap.Worksheet!.Cells[0].Name);
    }

    [Fact]
    public void ReduceGroupByAttribute_IsIgnoredInsideSwitch()
    {
        const string xml = """
                           <Integration><Steps><Switch><Branch>
                             <Reduce GroupBy="old" />
                             <Reduce GroupByField="Category" />
                           </Branch></Switch></Steps></Integration>
                           """;

        var definition = new IntegrationXmlSerializer().Deserialize(xml);
        var switchStep = Assert.IsType<SwitchStep>(Assert.Single(definition.Steps));
        var steps = Assert.Single(switchStep.Branches).Steps;

        Assert.True(string.IsNullOrEmpty(Assert.IsType<ReduceStep>(steps[0]).GroupByField));
        Assert.Equal("Category", Assert.IsType<ReduceStep>(steps[1]).GroupByField);
    }

    [Theory]
    [InlineData("Key")]
    [InlineData("Scenario")]
    [InlineData("ScenarioName")]
    [InlineData("Id")]
    public void MockNameAliases_AreNotInterpreted(string attribute)
    {
        foreach (var stepName in new[] { "CsvInput", "SqlProvider" })
        foreach (var direct in new[] { false, true })
        {
            var source = DeserializeMock(stepName, $"{attribute}=\"old\"", "Name,Value\nAlice,1", direct);
            Assert.True(string.IsNullOrEmpty(source.Name));
            Assert.Contains("Alice,1", source.Content);
        }
    }

    [Theory]
    [InlineData("Path")]
    [InlineData("File")]
    [InlineData("Filename")]
    [InlineData("FileName")]
    [InlineData("MockCsvFilePath")]
    [InlineData("MockFilePath")]
    [InlineData("MockDataFilePath")]
    [InlineData("MockPath")]
    [InlineData("MockCsv")]
    public void MockPathAliases_AreNotInterpreted(string attribute)
    {
        foreach (var stepName in new[] { "CsvInput", "SqlProvider" })
        foreach (var direct in new[] { false, true })
        {
            var source = DeserializeMock(stepName, $"Name=\"sample\" {attribute}=\"missing.csv\"", "Name,Value\nAlice,1", direct);
            Assert.Equal("sample", source.Name);
            Assert.True(string.IsNullOrEmpty(source.FilePath));
            Assert.Contains("Alice,1", source.Content);
        }
    }

    [Theory]
    [InlineData("RawText")]
    [InlineData("Text")]
    [InlineData("Value")]
    public void MockContentAliases_AreNotInterpreted(string attribute)
    {
        foreach (var stepName in new[] { "CsvInput", "SqlProvider" })
        foreach (var direct in new[] { false, true })
        {
            var source = DeserializeMock(stepName, $"Name=\"sample\" {attribute}=\"old\"", "", direct);
            Assert.Equal("sample", source.Name);
            Assert.True(string.IsNullOrEmpty(source.Content));
        }
    }

    [Theory]
    [InlineData("CsvInput")]
    [InlineData("SqlProvider")]
    public void MockContentAttribute_IsInterpreted(string stepName)
    {
        foreach (var direct in new[] { false, true })
            Assert.Equal("value", DeserializeMock(stepName, "Name=\"sample\" Content=\"value\"", "", direct).Content);
    }

    [Theory]
    [InlineData("MockFilePath")]
    [InlineData("MockDataFilePath")]
    [InlineData("MockDataPath")]
    [InlineData("MockPath")]
    [InlineData("MockCsv")]
    public void StepMockPathAliases_AreNotInterpreted(string attribute)
    {
        var xml = $"<Integration><Steps><CsvInput {attribute}=\"missing.csv\" /></Steps></Integration>";

        var input = Assert.IsType<CsvInputStep>(Assert.Single(new IntegrationXmlSerializer().Deserialize(xml).Steps));

        Assert.True(string.IsNullOrEmpty(input.MockCsvFilePath));
        Assert.Empty(input.MockDataSources);
    }

    [Fact]
    public void CanonicalMockAttributes_ResolveAndRoundTrip()
    {
        const string xml = """
                           <Integration><Steps><CsvInput>
                             <MockDataSources>
                               <MockData Name="Inline">Name,Value
                           Alice,1</MockData>
                               <MockData Name="File" FilePath="SampleFiles/Input1.csv" />
                             </MockDataSources>
                           </CsvInput></Steps></Integration>
                           """;
        var serializer = new IntegrationXmlSerializer();
        var input = Assert.IsType<CsvInputStep>(Assert.Single(serializer.Deserialize(xml, AppContext.BaseDirectory).Steps));

        Assert.Contains("Alice,1", input.MockDataSources["Inline"].Content);
        Assert.True(File.Exists(input.MockDataSources["File"].FilePath));
        var serialized = XDocument.Parse(serializer.Serialize(new IntegrationDefinition { Steps = [input] }));
        var sources = serialized.Root!.Element("Steps")!.Element("CsvInput")!.Element("MockDataSources")!.Elements().ToList();
        Assert.Equal("Inline", (string?)sources[0].Attribute("Name"));
        Assert.Contains("Alice,1", sources[0].Value);
        Assert.Equal("File", (string?)sources[1].Attribute("Name"));
        Assert.Equal(input.MockDataSources["File"].FilePath, (string?)sources[1].Attribute("FilePath"));
    }

    [Theory]
    [InlineData("CsvInput", "MockCsv")]
    [InlineData("CsvInput", "MockData")]
    [InlineData("SqlProvider", "MockCsv")]
    [InlineData("SqlProvider", "MockData")]
    public void DirectMockElements_KeepTheirInlineData(string stepName, string element)
    {
        var xml = $"<Integration><Steps><{stepName}><{element}>Name,Value\nAlice,1</{element}></{stepName}></Steps></Integration>";
        var step = Assert.Single(new IntegrationXmlSerializer().Deserialize(xml).Steps);
        var (mockCsv, mockData, sources) = step switch
        {
            InputStep input => (input.MockCsv, input.MockData, input.MockDataSources),
            ExternalProviderStep provider => (provider.MockCsv, provider.MockData, provider.MockDataSources),
            _ => throw new InvalidOperationException("Unexpected step type")
        };

        Assert.Contains("Alice,1", element == "MockCsv" ? mockCsv : mockData);
        Assert.Contains("Alice,1", Assert.Single(sources).Value.Content);
    }

    [Theory]
    [InlineData("CsvInput")]
    [InlineData("SqlProvider")]
    public void MockCsvFilePath_ResolvesForInputAndExternalProviders(string stepName)
    {
        var xml = $"<Integration><Steps><{stepName} MockCsvFilePath=\"SampleFiles/Input1.csv\" /></Steps></Integration>";
        var step = Assert.Single(new IntegrationXmlSerializer().Deserialize(xml, AppContext.BaseDirectory).Steps);
        var (path, sources) = step switch
        {
            InputStep input => (input.MockCsvFilePath, input.MockDataSources),
            ExternalProviderStep provider => (provider.MockCsvFilePath, provider.MockDataSources),
            _ => throw new InvalidOperationException("Unexpected step type")
        };

        Assert.True(File.Exists(path));
        Assert.Equal(path, Assert.Single(sources).Value.FilePath);
    }

    [Theory]
    [InlineData("MockDataSources", "MockData")]
    [InlineData("Mocks", "Mock")]
    [InlineData("Mocks", "MockDataSource")]
    [InlineData("Mocks", "MockDataEntry")]
    [InlineData("Mocks", "MockItem")]
    public void AlternateMockElements_StillLoad(string container, string item)
    {
        foreach (var stepName in new[] { "CsvInput", "SqlProvider" })
        {
            var xml = $"<Integration><Steps><{stepName}><{container}><{item} Name=\"sample\">Name,Value\nAlice,1</{item}></{container}></{stepName}></Steps></Integration>";
            var step = Assert.Single(new IntegrationXmlSerializer().Deserialize(xml).Steps);
            var sources = step switch
            {
                InputStep input => input.MockDataSources,
                ExternalProviderStep provider => provider.MockDataSources,
                _ => throw new InvalidOperationException("Unexpected step type")
            };

            Assert.Contains("Alice,1", sources["sample"].Content);
        }
    }

    private static MockDataSource DeserializeMock(string stepName, string attributes, string content, bool direct)
    {
        var mock = $"<MockData {attributes}>{content}</MockData>";
        var mocks = direct ? mock : $"<MockDataSources>{mock}</MockDataSources>";
        var xml = $"<Integration><Steps><{stepName}>{mocks}</{stepName}></Steps></Integration>";
        var step = Assert.Single(new IntegrationXmlSerializer().Deserialize(xml).Steps);
        return step switch
        {
            InputStep input => Assert.Single(input.MockDataSources).Value,
            ExternalProviderStep provider => Assert.Single(provider.MockDataSources).Value,
            _ => throw new InvalidOperationException("Unexpected step type")
        };
    }
}