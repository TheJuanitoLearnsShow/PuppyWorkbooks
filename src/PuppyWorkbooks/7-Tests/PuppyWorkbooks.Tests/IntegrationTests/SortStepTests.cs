using System.Xml.Linq;
using PuppyWorkbooks.Integration;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Tests.IntegrationTests;

public sealed class SortStepTests
{
    [Fact]
    public void SortStep_DeserializesAndSerializesConfiguration()
    {
        const string xml = """
                           <Integration Name="Sort">
                             <Steps>
                               <Sort Id="sort" Field="Rank" Descending="true" />
                             </Steps>
                           </Integration>
                           """;
        var serializer = new IntegrationXmlSerializer();

        var definition = serializer.Deserialize(xml);
        var step = Assert.Single(definition.Steps);
        Assert.Equal("SortStep", step.GetType().Name);

        var serialized = XDocument.Parse(serializer.Serialize(definition));
        var sort = Assert.Single(serialized.Root!.Element("Steps")!.Elements());
        Assert.Equal("Sort", sort.Name.LocalName);
        Assert.Equal("Rank", (string?)sort.Attribute("Field"));
        Assert.Equal("true", (string?)sort.Attribute("Descending"));
    }

    [Theory]
    [InlineData(false, "two-first,two-second,ten")]
    [InlineData(true, "ten,two-first,two-second")]
    public async Task SortStep_SortsMappedFilteredRecordsNumerically(bool descending, string expectedOrder)
    {
        var xml = $$"""
                    <Integration Name="Sort">
                      <Steps>
                        <MemoryProvider Id="source" />
                        <Map Id="map">
                          <Worksheet>
                            <Cells>
                              <WorkCell><Id>1</Id><Name>Name</Name><Formula>InputRecord.Name</Formula></WorkCell>
                              <WorkCell><Id>2</Id><Name>Rank</Name><Formula>Value(InputRecord.Rank)</Formula></WorkCell>
                            </Cells>
                          </Worksheet>
                        </Map>
                        <Filter Id="filter">
                          <Worksheet>
                            <Cells>
                              <WorkCell><Id>1</Id><Name>Keep</Name><Formula>InputRecord.Rank &gt; 0</Formula></WorkCell>
                            </Cells>
                          </Worksheet>
                        </Filter>
                        <Sort Id="sort" Field="Rank" Descending="{{descending.ToString().ToLowerInvariant()}}" />
                        <MemoryProvider Id="sink" />
                      </Steps>
                    </Integration>
                    """;
        var definition = new IntegrationXmlSerializer().Deserialize(xml);
        var output = new List<IntegrationRecord>();
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[]
            {
                new { Name = "ten", Rank = 10 },
                new { Name = "two-first", Rank = 2 },
                new { Name = "ignored", Rank = 0 },
                new { Name = "two-second", Rank = 2 }
            },
            Action = output.Add
        });

        var result = await runner.RunAsync(definition);

        Assert.Equal(4, result.Read);
        Assert.Equal(1, result.Excluded);
        Assert.Equal(expectedOrder.Split(','), output.Select(record => record["Name"]));
        var expectedRanks = descending ? new[] { 10d, 2d, 2d } : new[] { 2d, 2d, 10d };
        Assert.Equal(expectedRanks, output.Select(record => Convert.ToDouble(record["Rank"])));
    }

    [Fact]
    public async Task SortStep_AfterReduceSortsFinalGroupResults()
    {
        const string xml = """
                           <Integration Name="SortReducedGroups">
                             <Steps>
                               <MemoryProvider Id="source" />
                               <Reduce Id="reduce" GroupByField="Category" OutputField="Total">
                                 <InitialStateJson>0</InitialStateJson>
                                 <Worksheet>
                                   <Cells>
                                     <WorkCell><Id>1</Id><Name>Total</Name><Formula>State + Value(InputRecord.Amount)</Formula></WorkCell>
                                   </Cells>
                                 </Worksheet>
                               </Reduce>
                               <Sort Id="sort" Field="Total" />
                               <MemoryProvider Id="sink" />
                             </Steps>
                           </Integration>
                           """;
        var definition = new IntegrationXmlSerializer().Deserialize(xml);
        var output = new List<IntegrationRecord>();
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[]
            {
                new { Category = "A", Amount = 5 },
                new { Category = "B", Amount = 1 },
                new { Category = "A", Amount = 2 },
                new { Category = "B", Amount = 3 }
            },
            Action = output.Add
        });

        await runner.RunAsync(definition);

        Assert.Equal(["B", "A"], output.Select(record => record["Category"]));
        Assert.Equal([4d, 7d], output.Select(record => Convert.ToDouble(record["Total"])));
    }

    [Fact]
    public async Task SortStep_ThrowsWhenSortFieldIsMissing()
    {
        var definition = new IntegrationDefinition
        {
            Steps =
            [
                new MemoryProviderStep { Id = "source" },
                new SortStep { Id = "sort", Field = "Missing" },
                new MemoryProviderStep { Id = "sink" }
            ]
        };
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            InputData = new[] { new { Name = "record" } }
        });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(definition));

        Assert.Contains("Missing", exception.Message);
    }
}