using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public class SortStepRunner
{
    private readonly ValueBinder _valueBinder = new ValueBinder();

    public List<PendingSortRecord> ExecuteSortStep(SortStep step, List<PendingSortRecord> records)
    {
        foreach (var pending in records)
        {
            if (!TryGetSortValue(pending.Record, step.Field, out _))
                throw new InvalidOperationException(
                    $"Sort '{step.Id}' references missing field '{step.Field}'.");
        }

        var sorted = step.Descending
            ? records.OrderByDescending(pending => GetSortValue(pending.Record, step.Field), SortValueComparer.Instance)
            : records.OrderBy(pending => GetSortValue(pending.Record, step.Field), SortValueComparer.Instance);
        return sorted.ToList();
    }

    private static object? GetSortValue(IntegrationRecord record, string fieldName)
    {
        TryGetSortValue(record, fieldName, out var value);
        return value;
    }

    private static bool TryGetSortValue(IntegrationRecord record, string fieldName, out object? value)
    {
        foreach (var field in record.Values)
        {
            if (!string.Equals(field.Key, fieldName, StringComparison.OrdinalIgnoreCase)) continue;
            value = field.Value;
            return true;
        }

        value = null;
        return false;
    }
    
}