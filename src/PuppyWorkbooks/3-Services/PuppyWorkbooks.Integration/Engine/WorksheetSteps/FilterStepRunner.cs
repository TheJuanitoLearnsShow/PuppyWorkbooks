using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public class FilterStepRunner
{
    private ValueBinder _valueBinder = new ValueBinder();

    public async Task<(bool ShouldKeepRecord, IntegrationStepDebug? Debug)> ExecuteFilterStep(
        FilterStep step,
        IntegrationRecord record,
        bool isDebug,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(step.Worksheet, record, token);
        var stepDebug = IntegrationDebugger.InitializeFilterDebug(step, isDebug, values);
        var last = values.Values.LastOrDefault();
        var keep = ValueBinder.ToBoolean(last);
        var shouldKeep = step.KeepWhenTrue ? keep : !keep;
        return (shouldKeep, stepDebug);
    }
}