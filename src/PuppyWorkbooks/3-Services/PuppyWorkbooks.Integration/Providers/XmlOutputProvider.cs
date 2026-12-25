using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class XmlOutputProvider : IOutputProvider
{
    private readonly string _path;
    private readonly XName _rootName;
    private readonly XName _recordName;
    private readonly List<XElement> _records = new();
    private int _lineNumber;

    public XmlOutputProvider(string path, string? rootElement = null, string? recordElement = null)
    {
        _path = path;
        _rootName = string.IsNullOrWhiteSpace(rootElement) ? "Records" : rootElement;
        _recordName = string.IsNullOrWhiteSpace(recordElement) ? "Record" : recordElement;
    }

    public XmlOutputProvider(XmlOutputProviderOptions options)
        : this(options.FilePath, options.XmlRootElement, options.XmlRecordElement)
    {
    }

    public ValueTask<OutputStatus> WriteAsync(IntegrationRecord record, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var element = new XElement(_recordName);
        foreach (var pair in record.Values)
            element.Add(new XElement(pair.Key, FormatValue(pair.Value)));
        _records.Add(element);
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
        var document = new XDocument(new XElement(_rootName, _records));
        await using var stream = File.Create(_path);
        await document.SaveAsync(stream, SaveOptions.None, CancellationToken.None);
    }

    private static string? FormatValue(object? value) => value switch
    {
        null => null,
        string text => text,
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}
