using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL.Worksheet;

public sealed class ReduceStepProcessor
{   
    private readonly ValueBinder _valueBinder = new ValueBinder();
    private readonly ReduceStep _stepDefinition;

    public ReduceStepProcessor(ReduceStep stepDefinition)
    {
        ArgumentNullException.ThrowIfNull(stepDefinition);

        _stepDefinition = stepDefinition;
    }

    public IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateBlock(
        int boundedCapacity,
        int maxDegreeOfParallelism,
        CancellationToken cancellationToken)
    {
        var initialStateNet = _stepDefinition.InitialState ?? ValueBinder.ParseInitialState(_stepDefinition.InitialStateJson)
        
        var initialState = ValueBinder.ConvertObjectToIntegrationRecord(initialStateNet);
        return new PartitionedAggregateBlock<
            IntegrationRecord,
            string,
            object?,
            IntegrationRecord>(

            // Grouping key
            keySelector: inputRecord => _stepDefinition.GroupByField != null ? inputRecord.GetValueAsString(_stepDefinition.GroupByField) : "NoKeys",
            
            
            // Initial state
            seed: inputRecord => initialState,

            // Update local aggregate
            accumulate: (current, sale) =>
                current with
                {
                    Count = current.Count + 1,
                    Total = current.Total + sale.Amount
                },

            // Merge partial aggregates
            merge: (left, right) =>
                new SalesAggregate(
                    Count: left.Count + right.Count,
                    Total: left.Total + right.Total
                ),

            // Generate final output
            resultSelector: (category, state) =>
                new SalesSummary(
                    Category: category,
                    Count: state.Count,
                    Total: state.Total),

            partitionCount: Environment.ProcessorCount,

            boundedCapacity: 1000,

            cancellationToken: cts.Token,

            comparer: StringComparer.OrdinalIgnoreCase
        );
    }

    public async Task<IntegrationRecord> ExecuteMapStep(
        IntegrationRecord inputRecord,
        CancellationToken token)
    {
        var values = await _valueBinder.EvaluateCells(_stepDefinition.Worksheet, inputRecord, token);
        // var stepDebug = isDebug
        //     ? new IntegrationStepDebug
        //     {
        //         Id = _stepDefinition.Id,
        //         StepType = "Map",
        //         Cells = values
        //     }
        //     : null;
        return new IntegrationRecord(values);
    }
}