using System.Text.Json;
using Windows.Storage.Pickers;
using PuppyWorkbooks;
using PuppyWorkbooks.Serialization;
using WinRT.Interop;

internal sealed class WorksheetLoader
{
    public static async Task<Dictionary<string, string>> LoadInputValuesAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path)) throw new FileNotFoundException("Input JSON file was not found.", path);

        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Input JSON must contain an object of formula values.");

        return document.RootElement.EnumerateObject().ToDictionary(
            property => property.Name,
            property => property.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);
    }

    public static async Task PickInputFileAsync(Action<string> setInputDataPath, Action<string> setStatus)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".json");
            InitializeWithWindow.Initialize(picker, App.GetActiveWindow());
            var file = await picker.PickSingleFileAsync();
            if (file is not null)
            {
                setInputDataPath(file.Path);
                setStatus($"Selected {Path.GetFileName(file.Path)}");
            }
        }
        catch (Exception exception)
        {
            setStatus($"Could not select input JSON: {exception.Message}");
        }
    }

    public static StartupDocument LoadStartupDocument()
    {
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var worksheetPath = args.FirstOrDefault(argument =>
            string.Equals(Path.GetExtension(argument), ".xml", StringComparison.OrdinalIgnoreCase) &&
            File.Exists(argument));

        var inputPath = ReadOption(args, "--input-data-path", "--inputDataPath", "-inputDataPath",
            "/inputDataPath", "--input-path", "--input", "--input-json", "-i");
        var scenario = ReadOption(args, "--scenario", "-scenario", "/scenario", "--scenario-name",
            "--scenarioName", "-scenarioName", "/scenarioName", "-s") ?? string.Empty;
        var testMode = ReadBooleanOption(args, "--test-mode", "--testMode", "-testMode",
            "/testMode", "--test");

        try
        {
            var worksheet = worksheetPath is null
                ? new WorkSheet { Name = "Untitled Worksheet" }
                : new WorkSheetSerializer().DeserializeFromXmlFile(worksheetPath);
            return new StartupDocument(worksheet, worksheetPath, inputPath, testMode, scenario,
                worksheetPath is null ? "Ready" : $"Opened {Path.GetFileName(worksheetPath)}");
        }
        catch (Exception exception)
        {
            return new StartupDocument(new WorkSheet { Name = "Untitled Worksheet" }, null, inputPath,
                testMode, scenario, $"Could not load worksheet: {exception.Message}");
        }
    }

    private static string? ReadOption(string[] args, params string[] keys)
    {
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            var equals = arg.IndexOf('=');
            if (equals > 0 && keys.Contains(arg[..equals], StringComparer.OrdinalIgnoreCase))
                return arg[(equals + 1)..];
            if (keys.Contains(arg, StringComparer.OrdinalIgnoreCase) && index + 1 < args.Length)
                return args[index + 1];
        }
        return null;
    }

    private static bool ReadBooleanOption(string[] args, params string[] keys)
    {
        for (var index = 0; index < args.Length; index++)
        {
            var arg = args[index];
            var equals = arg.IndexOf('=');
            if (equals > 0 && keys.Contains(arg[..equals], StringComparer.OrdinalIgnoreCase))
                return bool.TryParse(arg[(equals + 1)..], out var value) && value;
            if (!keys.Contains(arg, StringComparer.OrdinalIgnoreCase)) continue;
            if (index + 1 < args.Length && bool.TryParse(args[index + 1], out var nextValue))
                return nextValue;
            return true;
        }
        return false;
    }
}