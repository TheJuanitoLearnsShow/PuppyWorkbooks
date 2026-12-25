using System.Xml.Serialization;
using System.Xml.Linq;
using PuppyWorkbooks.Serialization;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration;

public sealed class IntegrationXmlSerializer
{
    private readonly XmlSerializer _serializer = new(typeof(IntegrationDefinition));

    public IntegrationDefinition Deserialize(string xml)
        => Deserialize(xml, baseDirectory: null);

    public IntegrationDefinition Deserialize(string xml, string? baseDirectory)
    {
        using var reader = new StringReader(NormalizeProviderElements(xml));
        var definition = (IntegrationDefinition)_serializer.Deserialize(reader)!;
        definition.SourceDirectory = baseDirectory;
        ResolveHttpConfigurations(definition);
        LoadReferencedWorksheets(definition, xml, baseDirectory);
        SecretManager.ResolveSecrets(definition);
        return definition;
    }


    private static void ResolveHttpConfigurations(IntegrationDefinition definition)
    {
        var configurations = definition.HttpConfigurations
            .Where(configuration => !string.IsNullOrWhiteSpace(configuration.Name))
            .ToDictionary(configuration => configuration.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var step in definition.Steps)
        {
            var configurationName = step switch
            {
                HttpProviderStep provider => provider.HttpConfiguration,
                _ => null
            };
            if (string.IsNullOrWhiteSpace(configurationName)) continue;
            if (!configurations.TryGetValue(configurationName, out var configuration))
                throw new InvalidOperationException($"HTTP configuration '{configurationName}' was not found.");
            if (step is HttpProviderStep providerStep) providerStep.ResolvedHttpConfiguration = configuration;
        }
    }

    public IntegrationDefinition DeserializeFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        return Deserialize(File.ReadAllText(fullPath), Path.GetDirectoryName(fullPath));
    }

    public string Serialize(IntegrationDefinition definition)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        _serializer.Serialize(writer, definition);
        return UseProviderElementNames(writer.ToString());
    }

    private static string NormalizeProviderElements(string xml)
    {
        var document = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        var stepElements = document.Root?.Element("Steps")?.Elements() ?? [];
        foreach (var element in stepElements)
        {
            NormalizeStepElement(element);
        }

        return document.ToString(SaveOptions.DisableFormatting);

        static void NormalizeStepElement(XElement element)
        {
            if (element.Name.LocalName.Equals("IOInput", StringComparison.OrdinalIgnoreCase))
            {
                var kindAttr = element.Attribute("Kind")?.Value;
                if (Enum.TryParse<InputKind>(kindAttr, out var kind))
                {
                    element.Name = element.Name.Namespace + kind.GetElementName();
                    element.Attribute("Kind")?.Remove();
                }
            }
            else if (element.Name.LocalName.Equals("IOOutput", StringComparison.OrdinalIgnoreCase))
            {
                var kindAttr = element.Attribute("Kind")?.Value;
                if (Enum.TryParse<OutputKind>(kindAttr, out var kind))
                {
                    element.Name = element.Name.Namespace + kind.GetElementName();
                    element.Attribute("Kind")?.Remove();
                }
            }


            if (element.Name.LocalName.Equals("Reduce", StringComparison.OrdinalIgnoreCase))
            {
                var groupByAttr = element.Attribute("GroupBy") ?? element.Attribute("GroupByField");
                if (groupByAttr is not null && element.Attribute("GroupByField") is null)
                {
                    element.SetAttributeValue("GroupByField", groupByAttr.Value);
                }

                if (element.Attribute("GroupBy") is not null)
                {
                    element.Attribute("GroupBy")?.Remove();
                }

                foreach (var childName in new[] { "GroupBy", "GroupByField" })
                {
                    var child = element.Element(childName);
                    if (child is null) continue;
                    element.SetAttributeValue("GroupByField", child.Value);
                    child.Remove();
                }
            }

            if (element.Name.LocalName.Equals("Switch", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var branch in element.Elements("Branch"))
                {
                    foreach (var child in branch.Elements())
                    {
                        NormalizeStepElement(child);
                    }
                }
            }
        }
    }

    private static string UseProviderElementNames(string xml)
    {
        var document = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        var stepElements = document.Root?.Element("Steps")?.Elements() ?? [];
        foreach (var element in stepElements)
        {
            if (element.Name.LocalName == "IOInput")
            {
                if (!Enum.TryParse((string?)element.Attribute("Kind"), out InputKind kind))
                    throw new InvalidOperationException("An input step has an unsupported provider kind.");

                element.Name = element.Name.Namespace + kind.GetElementName();
                element.Attribute("Kind")?.Remove();
            }
            else if (element.Name.LocalName == "IOOutput")
            {
                if (!Enum.TryParse((string?)element.Attribute("Kind"), out OutputKind kind))
                    throw new InvalidOperationException("An output step has an unsupported provider kind.");

                element.Name = element.Name.Namespace + kind.GetElementName();
                element.Attribute("Kind")?.Remove();
            }
        }

        var declaration = document.Declaration is null ? string.Empty : document.Declaration + Environment.NewLine;
        return declaration + (document.Root?.ToString(SaveOptions.DisableFormatting) ?? string.Empty);
    }

    private static void LoadReferencedWorksheets(IntegrationDefinition definition, string xml,
        string? baseDirectory)
    {
        var document = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
        var steps = definition.Steps;
        var stepElements = document.Root?.Element("Steps")?.Elements().ToList() ?? [];

        for (var index = 0; index < steps.Count; index++)
        {
            LoadWorksheetReferences(steps[index], stepElements.ElementAtOrDefault(index), baseDirectory);
            LoadMockReferences(steps[index], stepElements.ElementAtOrDefault(index), baseDirectory);
        }
    }

    private static void LoadWorksheetReferences(IntegrationStep step, XElement? stepElement, string? baseDirectory)
    {
        var worksheetElement = stepElement?.Element("Worksheet");
        if (worksheetElement is not null)
        {
            var path = (string?)worksheetElement.Attribute("FilePath")
                       ?? (string?)worksheetElement.Attribute("Path")
                       ?? (string?)worksheetElement.Attribute("File")
                       ?? (string?)worksheetElement.Attribute("Filename")
                       ?? (string?)worksheetElement.Attribute("FileName");

            path ??= (string?)worksheetElement.Element("FilePath")
                     ?? (string?)worksheetElement.Element("Path")
                     ?? (string?)worksheetElement.Element("Filename")
                     ?? (string?)worksheetElement.Element("FileName");

            // Also accept <Worksheet>worksheet.xml</Worksheet> as a concise
            // reference form.
            if (string.IsNullOrWhiteSpace(path) && !worksheetElement.Elements().Any())
                path = worksheetElement.Value.Trim();

            if (!string.IsNullOrWhiteSpace(path))
            {
                var fullPath = Path.IsPathRooted(path)
                    ? path
                    : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), path);
                fullPath = Path.GetFullPath(fullPath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Worksheet file '{path}' was not found.", fullPath);

                step.WorksheetPath = fullPath;
                step.Worksheet = new WorkSheetSerializer().DeserializeFromXmlFile(fullPath);
            }
        }

        if (step is SwitchStep switchStep && stepElement is not null)
        {
            var branchElements = stepElement.Elements("Branch").ToList();
            for (var index = 0; index < switchStep.Branches.Count; index++)
            {
                var branch = switchStep.Branches[index];
                var branchElement = branchElements.ElementAtOrDefault(index);
                var childElements = branchElement?.Elements().Where(e => e.Name.LocalName != "Worksheet").ToList() ??
                                    [];
                for (var childIndex = 0; childIndex < branch.Steps.Count; childIndex++)
                    LoadWorksheetReferences(branch.Steps[childIndex], childElements.ElementAtOrDefault(childIndex),
                        baseDirectory);
            }
        }
    }

    private static void LoadMockReferences(IntegrationStep step, XElement? stepElement, string? baseDirectory)
    {
        if (step is ExternalProviderStep providerStep)
        {
            LoadExternalMockReferences(providerStep, stepElement, baseDirectory);
            return;
        }

        if (step is not InputStep inputStep) return;

        inputStep.MockDataSources.Clear();

        var candidateElements = new List<XElement>();

        if (stepElement is not null)
        {
            var containers = stepElement.Elements().Where(e =>
                e.Name.LocalName.Equals("MockDataSources", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("Mocks", StringComparison.OrdinalIgnoreCase));

            foreach (var container in containers)
            {
                candidateElements.AddRange(container.Elements());
            }

            var directMocks = stepElement.Elements().Where(e =>
                e.Name.LocalName.Equals("MockData", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("MockCsv", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("Mock", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("MockDataSource", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("MockDataEntry", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("MockItem", StringComparison.OrdinalIgnoreCase));

            candidateElements.AddRange(directMocks);
        }

        foreach (var mockElem in candidateElements)
        {
            var name = (string?)mockElem.Attribute("Name")
                       ?? (string?)mockElem.Attribute("Key")
                       ?? (string?)mockElem.Attribute("Scenario")
                       ?? (string?)mockElem.Attribute("ScenarioName")
                       ?? (string?)mockElem.Attribute("Id")
                       ?? (string?)mockElem.Element("Name")
                       ?? (string?)mockElem.Element("Key")
                       ?? (string?)mockElem.Element("Scenario")
                       ?? (string?)mockElem.Element("ScenarioName")
                       ?? string.Empty;

            var path = (string?)mockElem.Attribute("FilePath")
                       ?? (string?)mockElem.Attribute("Path")
                       ?? (string?)mockElem.Attribute("File")
                       ?? (string?)mockElem.Attribute("Filename")
                       ?? (string?)mockElem.Attribute("FileName")
                       ?? (string?)mockElem.Attribute("MockCsvFilePath")
                       ?? (string?)mockElem.Attribute("MockFilePath")
                       ?? (string?)mockElem.Attribute("MockDataFilePath")
                       ?? (string?)mockElem.Attribute("MockPath")
                       ?? (string?)mockElem.Attribute("MockCsv")
                       ?? (string?)mockElem.Element("FilePath")
                       ?? (string?)mockElem.Element("Path")
                       ?? (string?)mockElem.Element("Filename")
                       ?? (string?)mockElem.Element("FileName");

            if (string.IsNullOrWhiteSpace(path) && !mockElem.Elements().Any())
            {
                var textCandidate = mockElem.Value.Trim();
                if (!textCandidate.Contains('\n') && !textCandidate.Contains('\r') &&
                    (textCandidate.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ||
                     textCandidate.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                     (!textCandidate.Contains(',') && !textCandidate.Contains('{') && !textCandidate.Contains('['))))
                {
                    var fileCheck = Path.IsPathRooted(textCandidate)
                        ? textCandidate
                        : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), textCandidate);
                    if (File.Exists(fileCheck))
                    {
                        path = textCandidate;
                    }
                }
            }

            var resolvedFilePath = string.Empty;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var fullPath = Path.IsPathRooted(path)
                    ? path
                    : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), path);
                fullPath = Path.GetFullPath(fullPath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Mock CSV file '{path}' was not found.", fullPath);

                resolvedFilePath = fullPath;
            }

            var rawContent = string.Empty;
            if (string.IsNullOrWhiteSpace(resolvedFilePath))
            {
                rawContent = (string?)mockElem.Attribute("Content")
                             ?? (string?)mockElem.Attribute("RawText")
                             ?? (string?)mockElem.Attribute("Text")
                             ?? (string?)mockElem.Attribute("Value")
                             ?? (string?)mockElem.Element("Content")
                             ?? (string?)mockElem.Element("RawText")
                             ?? (string?)mockElem.Element("Text")
                             ?? (string?)mockElem.Element("Value")
                             ?? (!mockElem.Elements().Any() ? mockElem.Value : string.Empty);
            }

            var mockSource = new MockDataSource
            {
                Name = name,
                FilePath = resolvedFilePath,
                Content = rawContent
            };

            var dictKey = !string.IsNullOrWhiteSpace(name) ? name : $"Mock_{inputStep.MockDataSources.Count + 1}";
            inputStep.MockDataSources[dictKey] = mockSource;
        }

        // Handle step-level legacy attributes/elements if no mock sources were loaded from child elements
        if (inputStep.MockDataSources.Count == 0)
        {
            var stepPath = (string?)stepElement?.Attribute("MockCsvFilePath")
                           ?? (string?)stepElement?.Attribute("MockFilePath")
                           ?? (string?)stepElement?.Attribute("MockDataFilePath")
                           ?? (string?)stepElement?.Attribute("MockDataPath")
                           ?? (string?)stepElement?.Attribute("MockPath")
                           ?? (string?)stepElement?.Attribute("MockCsv")
                           ?? (string?)stepElement?.Element("MockCsvFilePath")
                           ?? (string?)stepElement?.Element("MockFilePath")
                           ?? (string?)stepElement?.Element("MockDataFilePath")
                           ?? (!string.IsNullOrWhiteSpace(inputStep.MockCsvFilePath)
                               ? inputStep.MockCsvFilePath
                               : null);

            if (!string.IsNullOrWhiteSpace(stepPath))
            {
                var fullPath = Path.IsPathRooted(stepPath)
                    ? stepPath
                    : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), stepPath);
                fullPath = Path.GetFullPath(fullPath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Mock CSV file '{stepPath}' was not found.", fullPath);

                inputStep.MockCsvFilePath = fullPath;
                inputStep.MockDataSources["Default"] = new MockDataSource
                {
                    Name = "Default",
                    FilePath = fullPath
                };
            }
            else if (!string.IsNullOrWhiteSpace(inputStep.MockCsv) || !string.IsNullOrWhiteSpace(inputStep.MockData))
            {
                var inline = !string.IsNullOrWhiteSpace(inputStep.MockCsv) ? inputStep.MockCsv : inputStep.MockData;
                inputStep.MockDataSources["Default"] = new MockDataSource
                {
                    Name = "Default",
                    Content = inline
                };
            }
        }

        // Keep legacy properties in sync with first mock source if available
        if (inputStep.MockDataSources.Count > 0)
        {
            var first = inputStep.MockDataSources.Values.First();
            if (!string.IsNullOrWhiteSpace(first.FilePath))
            {
                inputStep.MockCsvFilePath = first.FilePath;
            }
            else if (!string.IsNullOrWhiteSpace(first.Content))
            {
                inputStep.MockCsv = first.Content;
                inputStep.MockData = first.Content;
            }
        }
    }

    private static void LoadExternalMockReferences(ExternalProviderStep step, XElement? stepElement,
        string? baseDirectory)
    {
        if (stepElement is not null)
        {
            var directMockElements = stepElement.Elements().Where(element =>
                element.Name.LocalName.Equals("MockData", StringComparison.OrdinalIgnoreCase) ||
                element.Name.LocalName.Equals("MockCsv", StringComparison.OrdinalIgnoreCase));

            foreach (var item in directMockElements)
            {
                var name = (string?)item.Attribute("Name") ?? (string?)item.Attribute("Key") ??
                    (string?)item.Attribute("Scenario") ?? (string?)item.Element("Name") ??
                    (string?)item.Element("Key") ?? (string?)item.Element("Scenario") ?? string.Empty;
                var path = (string?)item.Attribute("FilePath") ?? (string?)item.Attribute("Path") ??
                    (string?)item.Attribute("File") ?? (string?)item.Attribute("Filename") ??
                    (string?)item.Attribute("FileName") ?? (string?)item.Attribute("MockCsvFilePath") ??
                    (string?)item.Attribute("MockFilePath") ?? (string?)item.Attribute("MockDataFilePath") ??
                    (string?)item.Element("FilePath") ?? (string?)item.Element("Path") ??
                    (string?)item.Element("Filename") ?? (string?)item.Element("FileName");
                var content = (string?)item.Attribute("Content") ?? (string?)item.Attribute("RawText") ??
                    (string?)item.Element("Content") ?? (string?)item.Element("RawText") ??
                    (!item.Elements().Any() ? item.Value : string.Empty);
                var fullPath = string.Empty;
                if (!string.IsNullOrWhiteSpace(path))
                {
                    fullPath = Path.GetFullPath(Path.IsPathRooted(path)
                        ? path
                        : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), path));
                    if (!File.Exists(fullPath))
                        throw new FileNotFoundException($"Mock data file '{path}' was not found.", fullPath);
                }

                var source = new MockDataSource { Name = name, FilePath = fullPath, Content = content };
                var key = !string.IsNullOrWhiteSpace(name)
                    ? name
                    : step.MockDataSources.Count == 0
                        ? "Default"
                        : $"Mock_{step.MockDataSources.Count + 1}";
                step.MockDataSources[key] = source;
                if (item.Name.LocalName.Equals("MockCsv", StringComparison.OrdinalIgnoreCase))
                    step.MockCsv = content;
                else
                    step.MockData = content;
            }

            var containers = stepElement.Elements().Where(element =>
                element.Name.LocalName.Equals("MockDataSources", StringComparison.OrdinalIgnoreCase) ||
                element.Name.LocalName.Equals("Mocks", StringComparison.OrdinalIgnoreCase));

            foreach (var container in containers)
            {
                foreach (var item in container.Elements())
                {
                    var name = (string?)item.Attribute("Name") ?? (string?)item.Attribute("Key") ??
                        (string?)item.Attribute("Scenario") ?? string.Empty;
                    var path = (string?)item.Attribute("FilePath") ?? (string?)item.Attribute("Path") ??
                        (string?)item.Attribute("File") ?? (string?)item.Attribute("Filename") ??
                        (string?)item.Attribute("FileName");
                    var content = (string?)item.Attribute("Content") ?? (string?)item.Attribute("RawText") ??
                        (string?)item.Element("Content") ?? (string?)item.Element("RawText") ??
                        (!item.Elements().Any() ? item.Value : string.Empty);

                    var fullPath = string.Empty;
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        fullPath = Path.GetFullPath(Path.IsPathRooted(path)
                            ? path
                            : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), path));
                        if (!File.Exists(fullPath))
                            throw new FileNotFoundException($"Mock data file '{path}' was not found.", fullPath);
                    }

                    var source = new MockDataSource { Name = name, FilePath = fullPath, Content = content };
                    var key = !string.IsNullOrWhiteSpace(name) ? name : $"Mock_{step.MockDataSources.Count + 1}";
                    step.MockDataSources[key] = source;
                }
            }
        }

        if (step.MockDataSources.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(step.MockCsvFilePath))
            {
                var fullPath = Path.GetFullPath(Path.IsPathRooted(step.MockCsvFilePath)
                    ? step.MockCsvFilePath
                    : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), step.MockCsvFilePath));
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException($"Mock data file '{step.MockCsvFilePath}' was not found.",
                        fullPath);
                step.MockCsvFilePath = fullPath;
                step.MockDataSources["Default"] = new MockDataSource { Name = "Default", FilePath = fullPath };
            }
            else
            {
                var inline = !string.IsNullOrWhiteSpace(step.MockCsv) ? step.MockCsv : step.MockData;
                if (!string.IsNullOrWhiteSpace(inline))
                    step.MockDataSources["Default"] = new MockDataSource { Name = "Default", Content = inline };
            }
        }

        foreach (var source in step.MockDataSources.Values)
        {
            if (string.IsNullOrWhiteSpace(source.FilePath)) continue;
            var fullPath = Path.GetFullPath(Path.IsPathRooted(source.FilePath)
                ? source.FilePath
                : Path.Combine(baseDirectory ?? Directory.GetCurrentDirectory(), source.FilePath));
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"Mock data file '{source.FilePath}' was not found.", fullPath);
            source.FilePath = fullPath;
        }

        if (step.MockDataSources.Count > 0)
        {
            var first = step.MockDataSources.Values.First();
            if (!string.IsNullOrWhiteSpace(first.FilePath))
                step.MockCsvFilePath = first.FilePath;
            else if (!string.IsNullOrWhiteSpace(first.Content))
            {
                step.MockCsv = first.Content;
                step.MockData = first.Content;
            }
        }
    }
}