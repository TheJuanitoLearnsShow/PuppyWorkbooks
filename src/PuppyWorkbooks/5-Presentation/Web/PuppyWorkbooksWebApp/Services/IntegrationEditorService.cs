using System.Text.Json;
using PuppyWorkbooks.Integration;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooksWebApp.Services;

public sealed class IntegrationEditorService
{
    private readonly string _baseDirectory;

    public IntegrationEditorService(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        _baseDirectory = Path.GetFullPath(baseDirectory);
    }

    public async Task<IntegrationRunResponse> RunAsync(IntegrationRunRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Xml);

        object? inputData = null;
        if (!string.IsNullOrWhiteSpace(request.InputDataJson))
        {
            using var inputDocument = JsonDocument.Parse(request.InputDataJson);
            if (inputDocument.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Input data must be a JSON object.");
            }

            inputData = request.InputDataJson;
        }

        var definition = new IntegrationXmlSerializer().Deserialize(request.Xml, _baseDirectory);
        var outputRecords = new List<Dictionary<string, object?>>();
        var runner = new IntegrationRunner(new IntegrationRunnerOptions
        {
            Debug = request.Debug,
            UseMockDataForSteps = request.UseMockDataForSteps ?? "ALL",
            Scenario = request.Scenario,
            InputData = inputData,
            Action = record => outputRecords.Add(new Dictionary<string, object?>(record.Values,
                StringComparer.OrdinalIgnoreCase))
        });

        var result = await runner.RunAsync(definition, cancellationToken);
        return new IntegrationRunResponse(result.Read, result.Written, result.Excluded, outputRecords,
            result.FinalState?.Values, result.DebugData);
    }
}

public sealed class IntegrationRunRequest
{
    public string Xml { get; set; } = string.Empty;
    public string? UseMockDataForSteps { get; set; } = "ALL";
    public string? Scenario { get; set; }
    public bool Debug { get; set; }
    public string? InputDataJson { get; set; }
}

public sealed record IntegrationRunResponse(
    long Read,
    long Written,
    long Excluded,
    IReadOnlyList<Dictionary<string, object?>> OutputRecords,
    Dictionary<string, object?>? FinalState,
    IReadOnlyList<IntegrationDebugRow>? DebugData);
