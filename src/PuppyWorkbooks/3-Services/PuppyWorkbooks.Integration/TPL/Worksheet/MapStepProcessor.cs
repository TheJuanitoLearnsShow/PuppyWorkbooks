using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;
public sealed class MapStepProcessor
{   
    private readonly ValueBinder _valueBinder = new ValueBinder();
    private readonly MapStep _stepDefinition;
    private readonly TplDebugCollector? _debugCollector;

    public MapStepProcessor(MapStep stepDefinition, TplDebugCollector? debugCollector = null)
    {
        ArgumentNullException.ThrowIfNull(stepDefinition);

        _stepDefinition = stepDefinition;
        _debugCollector = debugCollector;
    }

    public IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        return new TransformBlock<IntegrationRecord,IntegrationRecord>(
            inputRow => ExecuteMapStep(inputRow, cancellationToken),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = maxDegreeOfParallelism,
                BoundedCapacity = boundedCapacity
            });
    }

    public async Task<IntegrationRecord> ExecuteMapStep(
        IntegrationRecord inputRecord,
        CancellationToken token)
    {
        var (record, stepDebug) = await ExecuteMapStep(inputRecord, _debugCollector is not null, token);
        if (_debugCollector is not null)
        {
            _debugCollector.AddStep(inputRecord, stepDebug);
            _debugCollector.Transfer(inputRecord, record);
        }

        return record;
    }

    public async Task<(IntegrationRecord Record, IntegrationStepDebug? Debug)> ExecuteMapStep(
        IntegrationRecord inputRecord,
        bool isDebug,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(_stepDefinition.Worksheet, inputRecord, token);
        var stepDebug = isDebug
            ? new IntegrationStepDebug
            {
                Id = _stepDefinition.Id,
                StepType = "Map",
                Cells = values
            }
            : null;
        return (new IntegrationRecord(values), stepDebug);
    }
}