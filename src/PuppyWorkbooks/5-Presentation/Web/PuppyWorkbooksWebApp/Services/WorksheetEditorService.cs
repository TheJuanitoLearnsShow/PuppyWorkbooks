using PuppyWorkbooks;
using PuppyWorkbooks.Serialization;

namespace PuppyWorkbooksWebApp.Services;

public sealed class WorksheetEditorService
{
    private readonly WorkSheetSerializer _serializer;
    private readonly WorkbookInterpreter _interpreter;

    public WorksheetEditorService(WorkSheetSerializer serializer, WorkbookInterpreter interpreter)
    {
        _serializer = serializer;
        _interpreter = interpreter;
    }

    public WorksheetDocument OpenXml(string xml)
    {
        return ToDocument(_serializer.DeserializeFromXmlString(xml));
    }

    public string SaveXml(WorksheetDocument worksheet)
    {
        return _serializer.SerializeToXmlString(ToWorkSheet(worksheet));
    }

    public async Task<WorksheetRunResponse> RunAsync(WorksheetRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var worksheet = ToWorkSheet(request.Worksheet);

        if (request.TestMode)
        {
            var scenarioResults = await _interpreter.ExecuteTestScenariosAsync(worksheet, request.Scenario,
                cancellationToken);
            return new WorksheetRunResponse(worksheet.Name, [], scenarioResults, true);
        }

        foreach (var input in request.InputOverrides)
        {
            worksheet.SetInputValue(input.Key, input.Value);
        }

        var throughCellCount = -1;
        if (request.ThroughCellIndex is int selectedIndex)
        {
            if (selectedIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(request.ThroughCellIndex),
                    "The selected worksheet cell index cannot be negative.");
            }

            if (selectedIndex >= worksheet.Cells.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(request.ThroughCellIndex),
                    "The selected worksheet cell does not exist.");
            }

            throughCellCount = selectedIndex + 1;
        }

        var results = new List<CellResult>();
        await foreach (var result in _interpreter.ExecuteAsync(worksheet, throughCellCount,
                           yieldResultsForEachCell: true, cancellationToken: cancellationToken))
        {
            results.Add(result);
        }

        return new WorksheetRunResponse(worksheet.Name, results, [], false);
    }

    private static WorksheetDocument ToDocument(WorkSheet worksheet)
    {
        return new WorksheetDocument
        {
            Name = worksheet.Name,
            Variables = new Dictionary<string, string>(worksheet.Variables, StringComparer.OrdinalIgnoreCase),
            Cells = worksheet.Cells.Select(cell => new WorksheetCellDocument
            {
                Id = cell.Id,
                Name = cell.Name,
                Formula = cell.Formula,
                Comments = cell.Comments
            }).ToList(),
            TestScenarios = worksheet.TestScenarios.Select(scenario => new WorksheetScenarioDocument
            {
                Name = scenario.Name,
                Inputs = scenario.Inputs.ToDictionary(input => input.Key, input => input.Value,
                    StringComparer.OrdinalIgnoreCase),
                ExpectedCells = scenario.ExpectedCells.Select(cell => new WorksheetExpectedCellDocument
                {
                    Name = cell.Name,
                    Value = cell.Value
                }).ToList()
            }).ToList()
        };
    }

    private static WorkSheet ToWorkSheet(WorksheetDocument worksheet)
    {
        ArgumentNullException.ThrowIfNull(worksheet);

        return new WorkSheet
        {
            Name = worksheet.Name ?? string.Empty,
            Variables = new Dictionary<string, string>(worksheet.Variables ?? [], StringComparer.OrdinalIgnoreCase),
            Cells = (worksheet.Cells ?? []).Select(cell => new WorkCell(cell.Id, cell.Name ?? string.Empty,
                cell.Formula ?? string.Empty, cell.Comments ?? string.Empty)).ToList(),
            TestScenarios = (worksheet.TestScenarios ?? []).Select(scenario => new WorkSheetTestScenario
            {
                Name = scenario.Name ?? string.Empty,
                Inputs = (scenario.Inputs ?? []).Select(input => new WorkSheetVariable
                {
                    Key = input.Key,
                    Value = input.Value
                }).ToList(),
                ExpectedCells = (scenario.ExpectedCells ?? []).Select(cell => new WorkSheetExpectedCell
                {
                    Name = cell.Name,
                    Value = cell.Value
                }).ToList()
            }).ToList()
        };
    }
}

public sealed class WorksheetDocument
{
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, string> Variables { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WorksheetCellDocument> Cells { get; set; } = [];
    public List<WorksheetScenarioDocument> TestScenarios { get; set; } = [];
}

public sealed class WorksheetCellDocument
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Formula { get; set; } = string.Empty;
    public string Comments { get; set; } = string.Empty;
}

public sealed class WorksheetScenarioDocument
{
    public string Name { get; set; } = string.Empty;
    public Dictionary<string, string> Inputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<WorksheetExpectedCellDocument> ExpectedCells { get; set; } = [];
}

public sealed class WorksheetExpectedCellDocument
{
    public string Name { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public sealed class WorksheetRunRequest
{
    public WorksheetDocument Worksheet { get; set; } = new();
    public int? ThroughCellIndex { get; set; }
    public Dictionary<string, string> InputOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool TestMode { get; set; }
    public string? Scenario { get; set; }
}

public sealed record WorksheetRunResponse(
    string WorksheetName,
    IReadOnlyList<CellResult> Results,
    IReadOnlyList<WorkSheetTestScenarioResult> Scenarios,
    bool TestMode);