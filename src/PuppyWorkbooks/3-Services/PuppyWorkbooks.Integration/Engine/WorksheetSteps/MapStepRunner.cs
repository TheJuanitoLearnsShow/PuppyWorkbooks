using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public class MapStepRunner
{
    private ValueBinder _valueBinder = new ValueBinder();

    public async Task<(IntegrationRecord Record, IntegrationStepDebug? Debug)> ExecuteMapStep(
        MapStep step,
        IntegrationRecord record,
        bool isDebug,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(step.Worksheet, record, token);
        var stepDebug = isDebug
            ? new IntegrationStepDebug
            {
                Id = step.Id,
                StepType = "Map",
                Cells = values
            }
            : null;
        return (new IntegrationRecord(values), stepDebug);
    }
}