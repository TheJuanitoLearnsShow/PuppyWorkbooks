namespace PuppyWorkbooks.Integration.Models.Output;

public enum OutputKind
{
    CSVWriter,
    JsonWriter,
    XmlWriter
}

public static class OutputKindXmlNames
{
    public static string GetElementName(this OutputKind kind) => kind switch
    {
        OutputKind.CSVWriter => "CsvOutput",
        OutputKind.JsonWriter => "JsonOutput",
        OutputKind.XmlWriter => "XmlOutput",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported output provider kind.")
    };

    public static bool TryParseElementName(string elementName, out OutputKind kind)
    {
        kind = elementName switch
        {
            "CsvOutput" => OutputKind.CSVWriter,
            "JsonOutput" => OutputKind.JsonWriter,
            "XmlOutput" => OutputKind.XmlWriter,
            _ => default
        };

        return elementName is "CsvOutput" or "JsonOutput" or "XmlOutput";
    }
}