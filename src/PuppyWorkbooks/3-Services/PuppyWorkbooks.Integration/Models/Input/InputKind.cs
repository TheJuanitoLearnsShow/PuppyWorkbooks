namespace PuppyWorkbooks.Integration.Models.Input;

public enum InputKind
{
    CSVReader,
    JsonReader,
    XmlReader,
    FileSystemReader,
    ServiceBusReader
}

public static class InputKindXmlNames
{
    public static string GetElementName(this InputKind kind) => kind switch
    {
        InputKind.CSVReader => "CsvInput",
        InputKind.JsonReader => "JsonInput",
        InputKind.XmlReader => "XmlInput",
        InputKind.FileSystemReader => "FileSystemInput",
        InputKind.ServiceBusReader => "ServiceBusInput",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported input provider kind.")
    };

    public static bool TryParseElementName(string elementName, out InputKind kind)
    {
        kind = elementName switch
        {
            "CsvInput" or "CsvInputProvider" => InputKind.CSVReader,
            "JsonInput" or "JsonInputProvider" => InputKind.JsonReader,
            "XmlInput" or "XmlInputProvider" => InputKind.XmlReader,
            "FileSystemInput" or "FileSystemInputProvider" => InputKind.FileSystemReader,
            "ServiceBusInput" or "ServiceBusInputProvider" => InputKind.ServiceBusReader,
            _ => default
        };

        return elementName is "CsvInput" or "CsvInputProvider"
            or "JsonInput" or "JsonInputProvider"
            or "XmlInput" or "XmlInputProvider"
            or "FileSystemInput" or "FileSystemInputProvider"
            or "ServiceBusInput" or "ServiceBusInputProvider";
    }
}