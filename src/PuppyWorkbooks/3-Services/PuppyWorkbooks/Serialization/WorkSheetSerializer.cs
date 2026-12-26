using System.Text.Json;
using System.Text;
using System.Xml.Serialization;
using System.Xml.Linq;
using System.Xml;

namespace PuppyWorkbooks.Serialization;

public class WorkSheetSerializer
{
    private readonly XmlSerializer _serializer = new(typeof(WorkSheet));
    private readonly JsonSerializerOptions _jsonOptions = new() { };

    public void SerializeToXmlFile(string filePath, WorkSheet worksheet)
    {
        File.WriteAllText(filePath, SerializeToXmlString(worksheet), new UTF8Encoding(false));
    }

    public WorkSheet DeserializeFromXmlFile(string filePath)
    {
        return DeserializeFromXmlString(File.ReadAllText(filePath));
    }

    public string SerializeToXmlString(WorkSheet worksheet)
    {
        using var writer = new Utf8StringWriter();
        _serializer.Serialize(writer, worksheet);
        return writer.ToString();
    }

    public WorkSheet DeserializeFromXmlString(string xml)
    {
        using var stringReader = new StringReader(xml);
        using var xmlReader = XmlReader.Create(stringReader, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        });
        var worksheet = (WorkSheet)_serializer.Deserialize(xmlReader)!;
        LoadVariables(worksheet, xml);
        return worksheet;
    }

    private static void LoadVariables(WorkSheet worksheet, string xml)
    {
        var variables = XDocument.Parse(xml).Root?.Element("Variables")?.Elements("Variable") ?? [];
        foreach (var variable in variables)
        {
            var key = variable.Element("Key")?.Value;
            if (!string.IsNullOrWhiteSpace(key))
                worksheet.Variables[key] = variable.Element("Value")?.Value ?? string.Empty;
        }
    }

    public void SerializeToJsonFile(string filePath, WorkSheet worksheet)
    {
        var json = JsonSerializer.Serialize(worksheet, _jsonOptions);
        File.WriteAllText(filePath, json);
    }

    public WorkSheet DeserializeFromJsonFile(string filePath)
    {
        var json = File.ReadAllText(filePath);
        return JsonSerializer.Deserialize<WorkSheet>(json, _jsonOptions) ?? new WorkSheet();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}