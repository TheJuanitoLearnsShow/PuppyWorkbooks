using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class OutputPipelineTests
{
    [Fact]
    public async Task OutputAsFirstStep_ProcessesOneDummyRow()
    {
        var records = new List<IntegrationRecord>();
        var definition = new IntegrationDefinition
        {
            Steps = [new MemoryProviderStep { Id = "sink" }]
        };
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            Action = record => records.Add(record)
        });

        var result = await runner.RunAsync(definition);

        Assert.Single(records);
        Assert.Equal(1, result.Written);
        Assert.True((bool)result.FinalState!["sink.Status"]!);
    }

    [Fact]
    public async Task CsvOutput_PassesRowsThroughWithDestinationAndLineNumber()
    {
        var path = Path.GetTempFileName();
        try
        {
            var records = new List<IntegrationRecord>();
            var definition = new IntegrationDefinition
            {
                Steps =
                [
                    new MemoryProviderStep { Id = "source" },
                    new CsvOutputStep { Id = "csv", FilePath = path },
                    new MemoryProviderStep { Id = "sink" }
                ]
            };
            var runner = new IntegrationRunner(new IntegrationRunnerOptions
            {
                InputData = "[{\"Name\":\"First\"},{\"Name\":\"Second\"}]",
                Action = record => records.Add(record)
            });

            await runner.RunAsync(definition);

            Assert.Equal(new[] { "Name", "First", "Second" }, await File.ReadAllLinesAsync(path));
            Assert.Equal(2, records.Count);
            Assert.Equal("First", records[0]["Name"]);
            Assert.Equal("Second", records[1]["Name"]);
            Assert.Equal(path, records[0]["csv.FilePath"]);
            Assert.Equal(path, records[1]["csv.FilePath"]);
            Assert.Equal(1, Convert.ToInt32(records[0]["csv.LineNumber"]));
            Assert.Equal(2, Convert.ToInt32(records[1]["csv.LineNumber"]));
        }
        finally
        {
            File.Delete(path);
        }
    }
}