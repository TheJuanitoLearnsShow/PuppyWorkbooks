using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public class ReduceStepRunner
{
    private readonly ValueBinder _valueBinder = new ValueBinder();

    public async Task<(IntegrationRecord Record, object? State, IntegrationStepDebug? Debug)> ExecuteReduceStep(
        ReduceStep step,
        IntegrationRecord record,
        object? state,
        bool isDebug,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(step.Worksheet, record, token,
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["State"] = state });
        var stepDebug = IntegrationDebugger.InitializeReduceDebugStep(step, isDebug, values);
        var next = !string.IsNullOrEmpty(step.OutputField) && values.TryGetValue(step.OutputField, out var fieldVal)
            ? fieldVal
            : values;
        var recordResult = ValueBinder.CreateStateRecord(step.OutputField, next);
        if (!string.IsNullOrWhiteSpace(step.GroupByField))
        {
            if (record.Values.TryGetValue(step.GroupByField, out var groupVal) &&
                !recordResult.Values.ContainsKey(step.GroupByField))
            {
                recordResult[step.GroupByField] = groupVal;
            }
        }
        return (recordResult, next, stepDebug);
    }
}