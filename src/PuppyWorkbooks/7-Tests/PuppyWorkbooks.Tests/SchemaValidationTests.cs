using System.Xml;
using System.Xml.Schema;

namespace PuppyWorkbooks.Tests;

public sealed class SchemaValidationTests
{
    [Theory]
    [InlineData("Map.xml")]
    [InlineData("Filter.xml")]
    [InlineData("Reduce.xml")]
    public void WorkSheetSchema_ValidatesIntegrationSampleWorksheets(string fileName)
    {
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "WorkSheet.xsd");
        var xmlPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", fileName);

        ValidateXml(xmlPath, schemaPath);
    }

    [Theory]
    [InlineData("TestWorkbook.xml")]
    [InlineData("InterpreterSample.xml")]
    [InlineData("TestScenarioWorkbook.xml")]
    public void WorkSheetSchema_ValidatesRootSampleWorksheets(string fileName)
    {
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "WorkSheet.xsd");
        var xmlPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", fileName);

        ValidateXml(xmlPath, schemaPath);
    }

    [Theory]
    [InlineData("CliMockData.xml")]
    [InlineData("CliMockDataAll.xml")]
    [InlineData("CliScenario.xml")]
    [InlineData("HttpMockData.xml")]
    [InlineData("HttpMockDataFile.xml")]
    [InlineData("HttpProviders.xml")]
    [InlineData("InputProviders.xml")]
    [InlineData("OutputProviders.xml")]
    [InlineData("FileEnumerationTest/FileSystemInput.xml")]
    [InlineData("MockCsvFilePath.xml")]
    [InlineData("MockCsvInline.xml")]
    [InlineData("MockDataMissing.xml")]
    [InlineData("MockDataVariousFormats.xml")]
    [InlineData("MockDeferredOutput.xml")]
    [InlineData("MockNotMatched.xml")]
    [InlineData("MockOutput.xml")]
    [InlineData("MockSqlOutput.xml")]
    [InlineData("MultipleMockDataSources.xml")]
    [InlineData("MultipleMockScenarios.xml")]
    [InlineData("ScenarioFallback.xml")]
    [InlineData("ServiceBusInput.xml")]
    [InlineData("Sort.xml")]
    [InlineData("Switch.xml")]
    [InlineData("TestIntegration.xml")]
    [InlineData("TestIntegrationWithFileReferences.xml")]
    [InlineData("TplCsvPipeline.xml")]
    [InlineData("TplEmptyInput.xml")]
    [InlineData("TplGroupedReduce.xml")]
    [InlineData("TplRunIntegrationChild.xml")]
    [InlineData("TplRunIntegrationParent.xml")]
    [InlineData("TplScenarioMock.xml")]
    [InlineData("TplSortMissingField.xml")]
    [InlineData("TplSwitchFanOut.xml")]
    [InlineData("TplSwitchReduce.xml")]
    [InlineData("UnifiedProvider.xml")]
    public void IntegrationSchema_ValidatesAllIntegrationSamples(string fileName)
    {
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "Integration.xsd");
        var xmlPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", fileName);

        ValidateXml(xmlPath, schemaPath);
    }

    [Theory]
    [InlineData("<Integration><Steps><IOInput Kind=\"CSVReader\" /></Steps></Integration>")]
    [InlineData("<Integration><Steps><IOOutput Kind=\"CSVWriter\" /></Steps></Integration>")]
    [InlineData("<Integration><Steps><Switch><Branch WorkCell=\"Selected\"><IOInput Kind=\"CSVReader\" /></Branch></Switch></Steps></Integration>")]
    [InlineData("<Integration><Steps><Switch><Branch WorkCell=\"Selected\"><IOOutput Kind=\"CSVWriter\" /></Branch></Switch></Steps></Integration>")]
    public void IntegrationSchema_RejectsLegacyGenericProviderElements(string xml)
    {
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "Integration.xsd");

        Assert.NotEmpty(GetValidationErrors(xml, schemaPath));
    }

    [Fact]
    public void IntegrationSchema_AcceptsCanonicalAttributesAndAlternateMockElements()
    {
        const string xml = """
                           <Integration><Steps>
                             <CsvInput MockCsvFilePath="mock.csv">
                               <MockDataSources><MockData Name="Attribute" Content="Value" /><MockData Name="Inline">Name,Value
                           Alice,1</MockData><MockData Name="File" FilePath="mock.csv" /></MockDataSources>
                               <Mocks><Mock Name="Other">Value</Mock><MockDataSource Name="Another">Value</MockDataSource></Mocks>
                             </CsvInput>
                             <Map><Worksheet FilePath="Map.xml" /></Map>
                             <Reduce GroupByField="Category" />
                             <Switch><Branch WorkCell="Selected"><Map><Worksheet FilePath="Map.xml" /></Map><Reduce GroupByField="Category" /></Branch></Switch>
                           </Steps></Integration>
                           """;
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "Integration.xsd");

        Assert.Empty(GetValidationErrors(xml, schemaPath));
    }

    [Theory]
    [InlineData("Path")]
    [InlineData("File")]
    [InlineData("Filename")]
    [InlineData("FileName")]
    public void IntegrationSchema_RejectsWorksheetPathAttributeAliases(string attribute)
    {
        var xml = $"<Integration><Steps><Map><Worksheet {attribute}=\"map.xml\" /></Map></Steps></Integration>";
        AssertInvalidAttribute(xml, attribute);
    }

    [Fact]
    public void IntegrationSchema_RejectsGroupByAttributeAtAnyStepDepth()
    {
        const string xml = """
                           <Integration><Steps>
                             <Reduce GroupBy="Category" />
                             <Switch><Branch WorkCell="Selected"><Reduce GroupBy="Category" /></Branch></Switch>
                           </Steps></Integration>
                           """;
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "Integration.xsd");

        var errors = GetValidationErrors(xml, schemaPath);
        Assert.Equal(2, errors.Count(error => error.Contains("GroupBy", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("Key")]
    [InlineData("Scenario")]
    [InlineData("ScenarioName")]
    [InlineData("Id")]
    [InlineData("Path")]
    [InlineData("File")]
    [InlineData("Filename")]
    [InlineData("FileName")]
    [InlineData("MockCsvFilePath")]
    [InlineData("MockFilePath")]
    [InlineData("MockDataFilePath")]
    [InlineData("MockPath")]
    [InlineData("MockCsv")]
    [InlineData("RawText")]
    [InlineData("Text")]
    [InlineData("Value")]
    public void IntegrationSchema_RejectsMockAttributeAliases(string attribute)
    {
        var xml = $"<Integration><Steps><CsvInput><MockDataSources><MockData {attribute}=\"old\" /></MockDataSources></CsvInput></Steps></Integration>";
        AssertInvalidAttribute(xml, attribute);
    }

    [Theory]
    [InlineData("MockFilePath")]
    [InlineData("MockDataFilePath")]
    [InlineData("MockDataPath")]
    [InlineData("MockPath")]
    [InlineData("MockCsv")]
    public void IntegrationSchema_RejectsStepMockPathAttributeAliases(string attribute)
    {
        var xml = $"<Integration><Steps><CsvInput {attribute}=\"mock.csv\" /></Steps></Integration>";
        AssertInvalidAttribute(xml, attribute);
    }

    private static void AssertInvalidAttribute(string xml, string attribute)
    {
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", "Integration.xsd");
        Assert.Contains(GetValidationErrors(xml, schemaPath), error => error.Contains(attribute, StringComparison.Ordinal));
    }


    private static void ValidateXml(string xmlPath, string schemaPath)
    {
        var xml = File.ReadAllText(xmlPath);
        Assert.Empty(GetValidationErrors(xml, schemaPath));
    }

    private static List<string> GetValidationErrors(string xml, string schemaPath)
    {
        var schemas = new XmlSchemaSet();
        schemas.Add(null, schemaPath);

        var settings = new XmlReaderSettings
        {
            ValidationType = ValidationType.Schema,
            Schemas = schemas,
            ValidationFlags = XmlSchemaValidationFlags.ProcessInlineSchema |
                              XmlSchemaValidationFlags.ProcessSchemaLocation |
                              XmlSchemaValidationFlags.ReportValidationWarnings
        };

        var errors = new List<string>();
        settings.ValidationEventHandler += (_, args) =>
        {
            if (args.Severity == XmlSeverityType.Error)
            {
                errors.Add($"Line {args.Exception.LineNumber}, Pos {args.Exception.LinePosition}: {args.Message}");
            }
        };

        using var reader = XmlReader.Create(new StringReader(xml), settings);
        while (reader.Read())
        {
        }

        return errors;
    }
}