using System.Text.Json;
using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class JsonOutputProvider : IOutputProvider
{
    private readonly string _path;
    private readonly List<Dictionary<string, object?>> _records = new();
    private int _lineNumber;

    public JsonOutputProvider(string path)
    {
        _path = path;
    }

    public JsonOutputProvider(JsonOutputProviderOptions options)
        : this(options.FilePath)
    {
    }

    public ValueTask<OutputStatus> WriteAsync(IntegrationRecord record, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _records.Add(new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase));
        _lineNumber++;
        var status = OutputStatus.Success($"Record written to {_path}");
        OutputStatusStorage.Set(this, status);
        return ValueTask.FromResult(status);
    }

    public async IAsyncEnumerable<IntegrationRecord> IngestRowAsync(
        IntegrationRecord? input = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (input is null)
            yield break;

        await WriteAsync(input, cancellationToken).ConfigureAwait(false);
        yield return FileOutputRecord.WithLocation(input, _path, _lineNumber);
    }

    public async ValueTask DisposeAsync()
    {
        await using var stream = File.Create(_path);
        await JsonSerializer.SerializeAsync(stream, _records, new JsonSerializerOptions { WriteIndented = true });
    }
}
