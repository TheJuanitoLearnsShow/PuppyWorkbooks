using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CsvHelper;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

public sealed class HttpProvider : HttpProviderBase, IExternalDataStep
{
    private readonly string _endpoint;
    private readonly HttpMethod _method;
    private readonly string _jsonPath;
    private readonly HttpPayloadFormat _payloadFormat;

    public HttpProvider(HttpProviderSettings settings, string endpoint, string method, string jsonPath = "$",
        HttpPayloadFormat payloadFormat = HttpPayloadFormat.Json, IHttpClientFactory? httpClientFactory = null)
        : base(settings, httpClientFactory)
    {
        _endpoint = endpoint;
        _method = new HttpMethod(method);
        _jsonPath = string.IsNullOrWhiteSpace(jsonPath) ? "$" : jsonPath;
        _payloadFormat = payloadFormat;
    }

    public async IAsyncEnumerable<IntegrationRecord> IngestRowAsync(IntegrationRecord? input = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(_method, _endpoint,
            HasRequestBody(_method) && input is not null ? CreateContent(input) : null, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            OutputStatusStorage.Set(this, new OutputStatus(false,
                $"HTTP endpoint returned {(int)response.StatusCode}: {body}", 0));
            if (input is not null) yield return input;
            yield break;
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            OutputStatusStorage.Set(this,
                OutputStatus.Success($"HTTP endpoint returned {(int)response.StatusCode}.", input is null ? 0 : 1));
            if (input is not null) yield return input;
            yield break;
        }

        using var document = JsonDocument.Parse(body);
        foreach (var element in JsonPath.Select(document.RootElement, _jsonPath))
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException($"JSON path '{_jsonPath}' must select objects.");
            var values = element.EnumerateObject().ToDictionary(property => property.Name,
                property => ToValue(property.Value), StringComparer.OrdinalIgnoreCase);
            OutputStatusStorage.Set(this,
                OutputStatus.Success($"HTTP endpoint returned {(int)response.StatusCode}.", 1));
            yield return new IntegrationRecord(values);
        }
    }

    private HttpContent CreateContent(IntegrationRecord record) => _payloadFormat switch
    {
        HttpPayloadFormat.Json => new StringContent(JsonSerializer.Serialize(record.Values), Encoding.UTF8,
            "application/json"),
        HttpPayloadFormat.Xml => new StringContent(
            new XElement("Record", record.Values.Select(value => new XElement(value.Key, value.Value))).ToString(
                SaveOptions.DisableFormatting), Encoding.UTF8, "application/xml"),
        HttpPayloadFormat.Csv => new StringContent(CreateCsv(record), Encoding.UTF8, "text/csv"),
        _ => throw new InvalidOperationException($"Unsupported HTTP payload format '{_payloadFormat}'.")
    };

    private static bool HasRequestBody(HttpMethod method) =>
        method != HttpMethod.Get && method != HttpMethod.Head && method.Method is not ("OPTIONS" or "TRACE");

    private static object? ToValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => value.GetString(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
        JsonValueKind.Number => value.GetDouble(),
        _ => value.Clone()
    };

    private static string CreateCsv(IntegrationRecord record)
    {
        using var writer = new StringWriter();
        using var csv = new CsvWriter(writer, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var key in record.Values.Keys) csv.WriteField(key);
        csv.NextRecord();
        foreach (var value in record.Values.Values) csv.WriteField(value);
        csv.NextRecord();
        return writer.ToString();
    }
}