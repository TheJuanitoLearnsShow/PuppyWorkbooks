using PuppyWorkbooks.Integration;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.TPL;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class TplIntegrationRunnerTests
{
    [Fact]
    public async Task TplRunnerExecutesInputMapFilterSortAndCsvOutput()
    {
        var directory = CreateDirectory();
        try
        {
            var inputPath = Path.Combine(directory, "input.csv");
            var outputPath = Path.Combine(directory, "output.csv");
            await File.WriteAllTextAsync(inputPath,
                "Id,Name,Rank\n1,two-first,2\n2,ignored,0\n3,ten,10\n4,two-second,2\n");
            var definition = await LoadSampleWithReplacementsAsync("TplCsvPipeline.xml",
                ("__INPUT_PATH__", ToXmlPath(inputPath)), ("__OUTPUT_PATH__", ToXmlPath(outputPath)));

            var result = await new TplIntegrationRunner(boundedCapacity: 1).RunAsync(definition);

            Assert.Equal(4, result.Read);
            Assert.Equal(3, result.Written);
            Assert.Equal(1, result.Excluded);
            Assert.Null(result.DebugData);
            var lines = await File.ReadAllLinesAsync(outputPath);
            Assert.Equal(4, lines.Length);
            Assert.Contains("ten", lines[1]);
            Assert.Contains("two-first", lines[2]);
            Assert.Contains("two-second", lines[3]);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task TplRunnerCollectsDebugRowsForKeptAndFilteredRecords()
    {
        var directory = CreateDirectory();
        try
        {
            var inputPath = Path.Combine(directory, "input.csv");
            var outputPath = Path.Combine(directory, "output.csv");
            await File.WriteAllTextAsync(inputPath,
                "Id,Name,Rank\n1,two-first,2\n2,ignored,0\n3,ten,10\n4,two-second,2\n");
            var definition = await LoadSampleWithReplacementsAsync("TplCsvPipeline.xml",
                ("__INPUT_PATH__", ToXmlPath(inputPath)), ("__OUTPUT_PATH__", ToXmlPath(outputPath)));

            var result = await new TplIntegrationRunner(new IntegrationRunnerOptions { Debug = true }, 1)
                .RunAsync(definition);

            var debugRows = Assert.IsType<List<IntegrationDebugRow>>(result.DebugData);
            Assert.Equal(new[] { "ignored", "ten", "two-first", "two-second" },
                debugRows.Select(row => row.InputRow["Name"]));
            Assert.Equal(new[] { "IOInput", "Map", "Filter" }, debugRows[0].Steps.Select(step => step.StepType));
            Assert.All(debugRows.Skip(1), row => Assert.Equal(
                new[] { "IOInput", "Map", "Filter", "Sort", "IOOutput" },
                row.Steps.Select(step => step.StepType)));
            Assert.Equal(new[] { "source", "map", "filter", "sort", "sink" },
                debugRows[1].Steps.Select(step => step.Id));
            Assert.Equal(10d, Convert.ToDouble(debugRows[1].Steps[1].Cells["Rank"]));
            Assert.Equal(false, debugRows[0].Steps[2].Cells["Keep"]);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task TplRunnerCollectsReduceDebugForEveryConsumedRecord()
    {
        var definition = LoadSample("TplGroupedReduce.xml");
        var options = new IntegrationRunnerOptions
        {
            Debug = true,
            InputData = new[]
            {
                new { Category = "A", Amount = 10 },
                new { Category = "B", Amount = 20 },
                new { Category = "A", Amount = 30 }
            }
        };

        var result = await new TplIntegrationRunner(options, 1).RunAsync(definition);

        var debugRows = Assert.IsType<List<IntegrationDebugRow>>(result.DebugData);
        Assert.Equal(3, debugRows.Count);
        Assert.Equal(new[] { "MemoryProvider", "Reduce" }, debugRows[0].Steps.Select(step => step.StepType));
        Assert.Equal(10d, Convert.ToDouble(debugRows[0].Steps[1].Cells["Total"]));
        Assert.All(debugRows.Skip(1), row => Assert.Equal(
            new[] { "MemoryProvider", "Reduce", "Sort", "MemoryProvider" },
            row.Steps.Select(step => step.StepType)));
        Assert.Equal(new[] { 40d, 20d },
            debugRows.Skip(1).Select(row => Convert.ToDouble(row.Steps[1].Cells["Total"])));
    }

    [Fact]
    public async Task TplRunnerCollectsSwitchBranchDebugForFannedOutRows()
    {
        var definition = LoadSample("TplSwitchFanOut.xml");

        var result = await new TplIntegrationRunner(new IntegrationRunnerOptions
        {
            Debug = true,
            InputData = new[] { new { Value = 20 } },
            UseMockDataForSteps = "branchProvider"
        }, 1).RunAsync(definition);

        var debugRows = Assert.IsType<List<IntegrationDebugRow>>(result.DebugData);
        Assert.Equal(2, debugRows.Count);
        Assert.All(debugRows, row =>
        {
            Assert.Equal(new[] { "source", "switch", "sink" }, row.Steps.Select(step => step.Id));
            var switchDebug = row.Steps[1];
            Assert.Equal("Switch", switchDebug.StepType);
            var branch = Assert.Single(switchDebug.Branches!);
            Assert.True(branch.Executed);
            Assert.Equal(new[] { "High", "Higher" }, branch.Steps.Select(step => step.Cells["Result"]));
            Assert.All(branch.Steps, step => Assert.Equal("branchProvider", step.Id));
        });
        Assert.Equal(new[] { "High", "Higher" }, debugRows.Select(row => row.Steps[2].Cells["Result"]));
    }

    [Fact]
    public async Task TplRunnerReducesGroupsAndEmitsOneRecordPerGroup()
    {
        var output = new List<IntegrationRecord>();
        var definition = LoadSample("TplGroupedReduce.xml");
        var options = new IntegrationRunnerOptions
        {
            InputData = new[]
            {
                new { Category = "A", Amount = 10 },
                new { Category = "B", Amount = 20 },
                new { Category = "A", Amount = 30 }
            },
            Action = output.Add
        };

        var result = await new TplIntegrationRunner(options, 1).RunAsync(definition);

        Assert.Equal(3, result.Read);
        Assert.Equal(2, result.Written);
        Assert.Equal(new[] { "A", "B" }, output.Select(record => record["Category"]));
        Assert.Equal(new[] { 40d, 20d }, output.Select(record => Convert.ToDouble(record["Total"])));
    }

    [Fact]
    public async Task TplRunnerRunsSwitchBranchAndFansOutMockProviderRows()
    {
        var output = new List<IntegrationRecord>();
        var definition = LoadSample("TplSwitchFanOut.xml");

        await new TplIntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[] { new { Value = 20 } },
            UseMockDataForSteps = "branchProvider",
            Action = output.Add
        }, 1).RunAsync(definition);

        Assert.Equal(new[] { "High", "Higher" }, output.Select(record => record["Result"]));
        Assert.All(output, record => Assert.Equal(20L, Convert.ToInt64(record["Value"])));
    }

    [Fact]
    public async Task TplRunnerRetainsGroupedReduceStateAcrossSwitchRows()
    {
        var output = new List<IntegrationRecord>();
        var definition = LoadSample("TplSwitchReduce.xml");

        await new TplIntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[]
            {
                new { Category = "A", Amount = 10 },
                new { Category = "B", Amount = 20 },
                new { Category = "A", Amount = 30 }
            },
            Action = output.Add
        }, 1).RunAsync(definition);

        Assert.Equal(new[] { 10d, 20d, 40d }, output.Select(record => Convert.ToDouble(record["Total"])));
    }

    [Fact]
    public async Task TplRunnerSelectsScenarioMockAndMergesLaterInputRecords()
    {
        var output = new List<IntegrationRecord>();
        var definition = LoadSample("TplScenarioMock.xml");

        var result = await new TplIntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[] { new { Id = 1 }, new { Id = 2 } },
            UseMockDataForSteps = "scenarioInput",
            Scenario = "ScenarioB",
            Action = output.Add
        }, 1).RunAsync(definition);

        Assert.Equal(2, result.Read);
        Assert.Equal(2, result.Written);
        Assert.Equal(new[] { 1, 2 }, output.Select(record => Convert.ToInt32(record["Id"])));
        Assert.All(output, record => Assert.Equal("Selected", record["Label"]));
    }

    [Fact]
    public async Task TplRunnerMapEmitsOnlyMappedFields()
    {
        var output = new List<IntegrationRecord>();
        var definition = new IntegrationXmlSerializer().Deserialize("""
                                                                    <Integration Name="MapOutput">
                                                                      <Steps>
                                                                        <MemoryProvider Id="source" />
                                                                        <Map Id="map">
                                                                          <Worksheet>
                                                                            <Cells>
                                                                              <WorkCell><Id>1</Id><Name>Mapped</Name><Formula>InputRecord.Value</Formula></WorkCell>
                                                                            </Cells>
                                                                          </Worksheet>
                                                                        </Map>
                                                                        <MemoryProvider Id="sink" />
                                                                      </Steps>
                                                                    </Integration>
                                                                    """);

        await new TplIntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = "[{\"Value\":\"mapped value\",\"Previous\":\"stale value\"}]",
            Action = output.Add
        }, 1).RunAsync(definition);

        var record = Assert.Single(output);
        Assert.Equal("mapped value", record["Mapped"]);
        Assert.False(record.Values.ContainsKey("Value"));
        Assert.False(record.Values.ContainsKey("Previous"));
    }

    [Fact]
    public async Task TplRunnerRunsChildIntegrationUsingTplPipeline()
    {
        var definition = LoadSample("TplRunIntegrationParent.xml");
        var output = new List<IntegrationRecord>();
        var options = new IntegrationRunnerOptions
        {
            InputData = new { Id = 7, Name = "Puppy" },
            Action = output.Add
        };

        await new TplIntegrationRunner(options, 1).RunAsync(definition)
            .WaitAsync(TimeSpan.FromSeconds(5));

        var result = Assert.Single(output);
        Assert.Equal(7L, Convert.ToInt64(result["Id"]));
        Assert.Equal("Puppy", result["Name"]);
    }

    [Fact]
    public async Task TplRunnerPropagatesCancellationAndSortFaults()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var inputDefinition = LoadSample("TplSortMissingField.xml");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new TplIntegrationRunner(
                new IntegrationRunnerOptions { InputData = new[] { new { Name = "record" } } })
            .RunAsync(inputDefinition, cancellation.Token));

        var failureDefinition = LoadSample("TplSortMissingField.xml");
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => new TplIntegrationRunner(
                new IntegrationRunnerOptions { InputData = new[] { new { Name = "record" } } }, 1)
            .RunAsync(failureDefinition).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("Missing", exception.Message);
    }

    [Fact]
    public async Task TplRunnerHandlesAnEmptyInput()
    {
        var directory = CreateDirectory();
        try
        {
            var inputPath = Path.Combine(directory, "empty.csv");
            await File.WriteAllTextAsync(inputPath, "Name\n");
            var definition = await LoadSampleWithReplacementsAsync("TplEmptyInput.xml",
                ("__INPUT_PATH__", ToXmlPath(inputPath)));
            var result = await new TplIntegrationRunner().RunAsync(definition);
            Assert.Equal(0, result.Read);
            Assert.Equal(0, result.Written);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Test1bc()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory,
            "SampleFiles", "Integration", "1bc", "1bc-main-flow-integration.xml");
        var xml = await File.ReadAllTextAsync(samplePath);
        var definition = new IntegrationXmlSerializer().Deserialize(xml, Path.GetDirectoryName(samplePath));

        var result = await new TplIntegrationRunner().RunAsync(definition);

        Assert.NotNull(result);
        Assert.NotNull(result.FinalState);
        // total should be 374
    }
    private static IntegrationDefinition LoadSample(string fileName)
    {
        return new IntegrationXmlSerializer().DeserializeFile(GetSamplePath(fileName));
    }

    private static async Task<IntegrationDefinition> LoadSampleWithReplacementsAsync(string fileName,
        params (string Placeholder, string Value)[] replacements)
    {
        var path = GetSamplePath(fileName);
        var xml = await File.ReadAllTextAsync(path);
        foreach (var (placeholder, value) in replacements)
            xml = xml.Replace(placeholder, value, StringComparison.Ordinal);
        return new IntegrationXmlSerializer().Deserialize(xml, Path.GetDirectoryName(path));
    }

    private static string GetSamplePath(string fileName)
    {
        return Path.Combine(AppContext.BaseDirectory, "SampleFiles", "Integration", fileName);
    }

    private static string ToXmlPath(string path)
    {
        return path.Replace("\\", "/", StringComparison.Ordinal);
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "PuppyWorkbooks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}