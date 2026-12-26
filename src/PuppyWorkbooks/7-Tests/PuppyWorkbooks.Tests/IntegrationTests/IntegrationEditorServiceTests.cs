using System.Text.Json;
using PuppyWorkbooksWebApp.Services;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class IntegrationEditorServiceTests
{
    [Fact]
    public async Task RunAsync_UsesNamedMockScenarioAndReturnsDebugAndFinalRecord()
    {
        var service = new IntegrationEditorService(AppContext.BaseDirectory);
        var request = new IntegrationRunRequest
        {
            Xml = """
                  <Integration Name="Scenario test">
                    <Steps>
                      <CsvInput Id="source" FilePath="missing.csv">
                        <MockDataSources>
                          <MockData Name="Gold">Name
                  Chosen</MockData>
                          <MockData Name="Silver">Name
                  NotChosen</MockData>
                        </MockDataSources>
                      </CsvInput>
                      <Map Id="decorate">
                        <Worksheet>
                          <Name>Decorate</Name>
                          <Cells>
                            <WorkCell><Id>1</Id><Name>Result</Name><Formula>InputRecord.Name &amp; "!"</Formula></WorkCell>
                          </Cells>
                        </Worksheet>
                      </Map>
                    </Steps>
                  </Integration>
                  """,
            UseMockDataForSteps = "ALL",
            Scenario = "Gold",
            Debug = true
        };

        var result = await service.RunAsync(request);

        Assert.Equal(1, result.Read);
        Assert.Equal("Chosen!", result.FinalState!["Result"]);
        Assert.Single(result.DebugData!);
        Assert.Equal("Chosen", result.DebugData[0].InputRow["Name"]);
    }

    [Fact]
    public async Task RunAsync_ResolvesRunIntegrationFilesRelativeToConfiguredBaseDirectory()
    {
        var baseDirectory = Path.Combine(AppContext.BaseDirectory, $"integration-editor-{Guid.NewGuid():N}");
        Directory.CreateDirectory(baseDirectory);
        var childPath = Path.Combine(baseDirectory, "child.xml");
        await File.WriteAllTextAsync(childPath, """
            <Integration Name="Child">
              <Steps>
                <MemoryProvider Id="childInput" />
                <MemoryProvider Id="childOutput" />
              </Steps>
            </Integration>
            """);

        try
        {
            var service = new IntegrationEditorService(baseDirectory);
            var result = await service.RunAsync(new IntegrationRunRequest
            {
                Xml = """
                      <Integration Name="Parent">
                        <Steps>
                          <MemoryProvider Id="input" />
                          <RunIntegration Id="child" FilePath="child.xml" />
                        </Steps>
                      </Integration>
                      """,
                InputDataJson = "{\"OrderId\":42}",
                UseMockDataForSteps = "no-mock-steps"
            });

            Assert.Contains(result.OutputRecords, record => record.ContainsKey("OrderId"));
        }
        finally
        {
            Directory.Delete(baseDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task RunAsync_RejectsInvalidXml()
    {
        var service = new IntegrationEditorService(AppContext.BaseDirectory);

        await Assert.ThrowsAnyAsync<Exception>(() => service.RunAsync(new IntegrationRunRequest
        {
            Xml = "<Integration><Steps>",
            UseMockDataForSteps = "ALL"
        }));
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("[]")]
    public async Task RunAsync_RejectsInvalidOrNonObjectInputData(string inputDataJson)
    {
        var service = new IntegrationEditorService(AppContext.BaseDirectory);

        await Assert.ThrowsAnyAsync<JsonException>(() => service.RunAsync(new IntegrationRunRequest
        {
            Xml = "<Integration Name=\"Empty\"><Steps /></Integration>",
            InputDataJson = inputDataJson
        }));
    }
}
