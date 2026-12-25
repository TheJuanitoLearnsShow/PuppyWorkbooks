using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Providers;

internal static class FileOutputRecord
{
    public static IntegrationRecord WithLocation(IntegrationRecord record, string filePath, int lineNumber)
    {
        var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in record.Values)
            values[pair.Key] = pair.Value;

        values["FilePath"] = filePath;
        values["LineNumber"] = lineNumber;
        return new IntegrationRecord(values);
    }
}