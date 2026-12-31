using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class FilterStepProcessor
{   
    private ValueBinder _valueBinder = new ValueBinder();
    private readonly FilterStep _stepDefinition;

    public FilterStepProcessor(FilterStep stepDefinition)
    {
        ArgumentNullException.ThrowIfNull(stepDefinition);

        _stepDefinition = stepDefinition;
    }

    public IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        return new TransformManyBlock<IntegrationRecord, IntegrationRecord>(
            inputRecord => ExecuteFilterStep(inputRecord, cancellationToken),
            new ExecutionDataflowBlockOptions
            {
                MaxDegreeOfParallelism = maxDegreeOfParallelism,
                BoundedCapacity = boundedCapacity
            });

    }

    public async Task<IEnumerable<IntegrationRecord>> ExecuteFilterStep(
        IntegrationRecord inputRecord,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(_stepDefinition.Worksheet, inputRecord, token);
        // var stepDebug = IntegrationDebugger.InitializeFilterDebug(step, isDebug, values);
        var last = values.Values.LastOrDefault();
        var keep = ValueBinder.ToBoolean(last);
        var shouldKeep = _stepDefinition.KeepWhenTrue ? keep : !keep;
        return shouldKeep ? [inputRecord] : [];
    }
}