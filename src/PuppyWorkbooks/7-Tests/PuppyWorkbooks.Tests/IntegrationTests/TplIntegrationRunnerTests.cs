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