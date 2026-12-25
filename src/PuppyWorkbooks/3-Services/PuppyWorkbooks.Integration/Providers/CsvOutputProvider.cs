using System.Globalization;
using System.Runtime.CompilerServices;
using CsvHelper;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class CsvOutputProvider : IOutputProvider
{
    private readonly string _path;
    private int _lineNumber;
    private StreamWriter? _writer; private CsvWriter? _csv; private bool _headerWritten;

    public CsvOutputProvider(string path)
    {
        _path = path;
    }

    public CsvOutputProvider(CsvOutputProviderOptions options)
        : this(options.FilePath)
    {
    }

    public async ValueTask<OutputStatus> WriteAsync(IntegrationRecord record, CancellationToken cancellationToken = default)
    {
        _writer ??= new StreamWriter(_path); _csv ??= new CsvWriter(_writer, CultureInfo.InvariantCulture);
        if (!_headerWritten) { foreach (var key in record.Values.Keys) _csv.WriteField(key); await _csv.NextRecordAsync(); _headerWritten = true; }
        foreach (var value in record.Values.Values) _csv.WriteField(value); await _csv.NextRecordAsync(); await _writer.FlushAsync(cancellationToken);
        _lineNumber++;
        var status = OutputStatus.Success($"Record written to {_path}");
        OutputStatusStorage.Set(this, status);
        return status;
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

    public async ValueTask DisposeAsync() { if (_csv is not null) _csv.Dispose(); if (_writer is not null) await _writer.DisposeAsync(); }
}