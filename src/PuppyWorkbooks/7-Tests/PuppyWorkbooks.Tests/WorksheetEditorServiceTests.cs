using PuppyWorkbooks.Serialization;
using PuppyWorkbooksWebApp.Services;

namespace PuppyWorkbooks.Tests;

public class WorksheetEditorServiceTests
{
    private readonly WorksheetEditorService _service = new(new WorkSheetSerializer(), new WorkbookInterpreter());

    [Fact]
    public void OpenXmlAndSaveXml_PreserveWorksheetVariablesCellsAndScenarios()
    {
        const string xml = """
                           <?xml version="1.0" encoding="utf-8"?>
                           <WorkSheet>
                             <Name>Sample</Name>
                             <Variables><Variable><Key>Multiplier</Key><Value>2</Value></Variable></Variables>
                             <Cells><WorkCell><Id>7</Id><Name>Total</Name><Formula>5 * Multiplier</Formula><Comments>Note</Comments></WorkCell></Cells>
                             <TestScenarios><TestScenario Name="Triple"><Inputs><Variable><Key>Multiplier</Key><Value>3</Value></Variable></Inputs><ExpectedCells><Cell><Name>Total</Name><Value>15</Value></Cell></ExpectedCells></TestScenario></TestScenarios>
                           </WorkSheet>
                           """;

        var opened = _service.OpenXml(xml);
        var saved = _service.OpenXml(_service.SaveXml(opened));

        Assert.Equal("Sample", saved.Name);
        Assert.Equal("2", saved.Variables["Multiplier"]);
        var cell = Assert.Single(saved.Cells);
        Assert.Equal(7, cell.Id);
        Assert.Equal("Total", cell.Name);
        Assert.Equal("5 * Multiplier", cell.Formula);
        Assert.Equal("Note", cell.Comments);
        var scenario = Assert.Single(saved.TestScenarios);
        Assert.Equal("Triple", scenario.Name);
        Assert.Equal("3", scenario.Inputs["Multiplier"]);
        Assert.Equal("15", Assert.Single(scenario.ExpectedCells).Value);
    }

    [Fact]
    public async Task RunAsync_ThroughSelectedCell_IncludesItAndDoesNotMutateWorksheet()
    {
        var worksheet = new WorksheetDocument
        {
            Name = "Run sample",
            Variables = new Dictionary<string, string> { ["Multiplier"] = "2" },
            Cells =
            [
                new WorksheetCellDocument { Id = 1, Name = "First", Formula = "3 * Multiplier" },
                new WorksheetCellDocument { Id = 2, Name = "Second", Formula = "First + 1" }
            ]
        };

        var response = await _service.RunAsync(new WorksheetRunRequest
        {
            Worksheet = worksheet,
            ThroughCellIndex = 0,
            InputOverrides = new Dictionary<string, string> { ["Multiplier"] = "4" }
        });

        var result = Assert.Single(response.Results);
        Assert.Equal("First", result.CellName);
        Assert.Equal("12", result.DisplayOutput);
        Assert.Empty(response.Scenarios);
        Assert.Equal("2", worksheet.Variables["Multiplier"]);
        Assert.Equal("3 * Multiplier", worksheet.Cells[0].Formula);
    }

    [Fact]
    public async Task RunAsync_WithoutSelectedCell_RunsEveryCell()
    {
        var worksheet = new WorksheetDocument
        {
            Name = "Run all sample",
            Cells =
            [
                new WorksheetCellDocument { Id = 1, Name = "First", Formula = "2 + 3" },
                new WorksheetCellDocument { Id = 2, Name = "Second", Formula = "First * 2" }
            ]
        };

        var response = await _service.RunAsync(new WorksheetRunRequest { Worksheet = worksheet });

        Assert.Equal(2, response.Results.Count);
        Assert.Equal(["First", "Second"], response.Results.Select(result => result.CellName));
        Assert.Equal("10", response.Results[1].DisplayOutput);
    }

    [Fact]
    public async Task RunAsync_TestModeRunsNamedScenarioWithItsOwnInputs()
    {
        var worksheet = new WorksheetDocument
        {
            Name = "Scenario sample",
            Variables = new Dictionary<string, string> { ["Multiplier"] = "2" },
            Cells = [new WorksheetCellDocument { Id = 1, Name = "Total", Formula = "5 * Multiplier" }],
            TestScenarios =
            [
                new WorksheetScenarioDocument
                {
                    Name = "Triple",
                    Inputs = new Dictionary<string, string> { ["Multiplier"] = "3" },
                    ExpectedCells = [new WorksheetExpectedCellDocument { Name = "Total", Value = "15" }]
                }
            ]
        };

        var response = await _service.RunAsync(new WorksheetRunRequest
        {
            Worksheet = worksheet,
            TestMode = true,
            Scenario = "triple"
        });

        Assert.True(response.TestMode);
        Assert.Empty(response.Results);
        Assert.True(Assert.Single(response.Scenarios).Passed);
        Assert.Equal("2", worksheet.Variables["Multiplier"]);
    }

    [Fact]
    public void OpenXml_RejectsMalformedXml()
    {
        Assert.Throws<InvalidOperationException>(() => _service.OpenXml("<WorkSheet><Name>"));
    }
}