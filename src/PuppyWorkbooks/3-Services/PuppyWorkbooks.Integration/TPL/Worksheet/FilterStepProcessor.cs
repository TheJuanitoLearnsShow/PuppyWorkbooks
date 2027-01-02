using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class FilterStepProcessor
{   
    private ValueBinder _valueBinder = new ValueBinder();
    private readonly FilterStep _stepDefinition;
    private readonly TplDebugCollector? _debugCollector;

    public FilterStepProcessor(FilterStep stepDefinition, TplDebugCollector? debugCollector = null)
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
        var (shouldKeep, stepDebug) = await ExecuteFilterStep(inputRecord, _debugCollector is not null, token);
        if (_debugCollector is not null)
        {
            _debugCollector.AddStep(inputRecord, stepDebug);
            if (!shouldKeep) _debugCollector.Complete(inputRecord);
        }

        return shouldKeep ? [inputRecord] : [];
    }

    public async Task<(bool ShouldKeepRecord, IntegrationStepDebug? Debug)> ExecuteFilterStep(
        IntegrationRecord inputRecord,
        bool isDebug,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(_stepDefinition.Worksheet, inputRecord, token);
        var stepDebug = IntegrationDebugger.InitializeFilterDebug(_stepDefinition, isDebug, values);
        var last = values.Values.LastOrDefault();
        var keep = ValueBinder.ToBoolean(last);
        var shouldKeep = _stepDefinition.KeepWhenTrue ? keep : !keep;
        return (shouldKeep, stepDebug);
    }
}