using System.Runtime.InteropServices;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using PuppyWorkbooks;
using PuppyWorkbooks.Serialization;
using Windows.Storage.Pickers;
using WinRT.Interop;
using static Microsoft.UI.Reactor.Factories;

ReactorApp.Run<App>("PuppyWorkbooks.WinUI");

internal sealed class App : Component
{
    private static readonly Lazy<StartupDocument> Startup = new(WorksheetLoader.LoadStartupDocument);
    private static readonly Dictionary<string, string> EmptyVariableNameDrafts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly WorkSheetSerializer _serializer = new();
    private bool _isDraggingSplitter;
    private int _lastSplitterPositionX;
    private double _splitterWidth = 310;

    public override Element Render()
    {
        var (document, setDocument) = UseState(Startup.Value.Worksheet);
        var (filePath, setFilePath) = UseState(Startup.Value.FilePath);
        var (selectedIndex, setSelectedIndex) = UseState(
            document.Cells.Count == 0 ? -1 : 0);
        var (leftPanelWidth, setLeftPanelWidth) = UseState(310d);
        var (inputDataPath, setInputDataPath) = UseState(Startup.Value.InputDataPath);
        var (testMode, setTestMode) = UseState(Startup.Value.TestMode);
        var (scenario, setScenario) = UseState(Startup.Value.Scenario);
        var (status, setStatus) = UseState(Startup.Value.Status);
        var (results, setResults) = UseState(Array.Empty<string>());
        var (variableNameDrafts, setVariableNameDrafts) = UseState(EmptyVariableNameDrafts);

        void SetWorksheet(WorkSheet worksheet) => setDocument(worksheet);

        void SetVariables(Dictionary<string, string> variables)
        {
            var worksheet = CopyWorksheet(document);
            worksheet.Variables = variables;
            SetWorksheet(worksheet);
        }

        void UpdateVariableName(string oldName, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
            {
                setStatus("A worksheet variable must have a name.");
                return;
            }

            if (document.Variables.Keys.Any(key =>
                    !string.Equals(key, oldName, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(key, newName, StringComparison.OrdinalIgnoreCase)))
            {
                setStatus($"A worksheet variable named '{newName}' already exists.");
                return;
            }

            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var variable in document.Variables)
            {
                var name = string.Equals(variable.Key, oldName, StringComparison.OrdinalIgnoreCase)
                    ? newName
                    : variable.Key;
                variables.Add(name, variable.Value);
            }

            SetVariables(variables);
            var drafts = new Dictionary<string, string>(variableNameDrafts, StringComparer.OrdinalIgnoreCase);
            drafts.Remove(oldName);
            setVariableNameDrafts(drafts);
            setStatus($"Renamed worksheet variable to '{newName}'.");
        }

        void UpdateVariableValue(string name, string value)
        {
            var variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase)
            {
                [name] = value
            };
            SetVariables(variables);
        }

        void RemoveVariable(string name)
        {
            var variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase);
            variables.Remove(name);
            SetVariables(variables);
            var drafts = new Dictionary<string, string>(variableNameDrafts, StringComparer.OrdinalIgnoreCase);
            drafts.Remove(name);
            setVariableNameDrafts(drafts);
            setStatus($"Removed worksheet variable '{name}'.");
        }

        void AddVariable()
        {
            var variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase);
            var index = 1;
            string name;
            do
            {
                name = $"Variable{index++}";
            } while (variables.ContainsKey(name));

            variables.Add(name, string.Empty);
            SetVariables(variables);
            setStatus($"Added worksheet variable '{name}'.");
        }

        void UpdateCell(int index, Action<WorkCell> update)
        {
            if (index < 0 || index >= document.Cells.Count) return;
            var cells = document.Cells.Select(cell =>
                new WorkCell(cell.Id, cell.Name, cell.Formula, cell.Comments)).ToList();
            update(cells[index]);
            SetWorksheet(new WorkSheet
            {
                Name = document.Name,
                Variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase),
                Cells = cells,
                TestScenarios = document.TestScenarios
            });
        }

        async Task OpenWorksheetAsync()
        {
            try
            {
                var picker = new FileOpenPicker();
                picker.FileTypeFilter.Add(".xml");
                InitializeWithWindow.Initialize(picker, GetActiveWindow());
                var file = await picker.PickSingleFileAsync();
                if (file is null) return;

                var worksheet = _serializer.DeserializeFromXmlFile(file.Path);
                SetWorksheet(worksheet);
                setFilePath(file.Path);
                setSelectedIndex(worksheet.Cells.Count == 0 ? -1 : 0);
                setVariableNameDrafts(EmptyVariableNameDrafts);
                setResults([]);
                setStatus($"Opened {Path.GetFileName(file.Path)}");
            }
            catch (Exception exception)
            {
                setStatus($"Could not open worksheet: {exception.Message}");
            }
        }

        async Task SaveWorksheetAsync()
        {
            try
            {
                var targetPath = filePath;
                if (string.IsNullOrWhiteSpace(targetPath))
                {
                    var picker = new FileSavePicker
                    {
                        SuggestedFileName = string.IsNullOrWhiteSpace(document.Name) ? "Worksheet" : document.Name
                    };
                    picker.FileTypeChoices.Add("Worksheet XML", [".xml"]);
                    InitializeWithWindow.Initialize(picker, GetActiveWindow());
                    var file = await picker.PickSaveFileAsync();
                    if (file is null) return;
                    targetPath = file.Path;
                }

                _serializer.SerializeToXmlFile(targetPath, document);
                setFilePath(targetPath);
                setStatus($"Saved {Path.GetFileName(targetPath)}");
            }
            catch (Exception exception)
            {
                setStatus($"Could not save worksheet: {exception.Message}");
            }
        }

        async Task RunWorksheetAsync(bool throughSelectedCell)
        {
            try
            {
                if (throughSelectedCell && selectedIndex < 0)
                {
                    setStatus("Select a formula entry before running through it.");
                    return;
                }

                var worksheet = CopyWorksheet(document);
                if (throughSelectedCell)
                {
                    var includedCellNames = worksheet.Cells
                        .Take(selectedIndex + 1)
                        .Select(cell => cell.Name)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    worksheet.Cells = worksheet.Cells.Take(selectedIndex + 1).ToList();
                    if (testMode)
                    {
                        worksheet.TestScenarios = worksheet.TestScenarios.Select(testScenario =>
                            new WorkSheetTestScenario
                            {
                                Name = testScenario.Name,
                                Inputs = testScenario.Inputs,
                                ExpectedCells = testScenario.ExpectedCells
                                    .Where(expected => includedCellNames.Contains(expected.Name))
                                    .ToList()
                            }).ToList();
                    }
                }
                var interpreter = new WorkbookInterpreter();
                var output = new List<string>();
                if (testMode)
                {
                    var scenarioResults = await interpreter.ExecuteTestScenariosAsync(
                        worksheet,
                        string.IsNullOrWhiteSpace(scenario) ? null : scenario);
                    foreach (var scenarioResult in scenarioResults)
                    {
                        output.Add($"Scenario: {scenarioResult.Name}");
                        foreach (var cellResult in scenarioResult.ExpectedCells)
                        {
                            var actual = cellResult.ActualValue ?? cellResult.Error ?? "(no value)";
                            output.Add($"  {(cellResult.Passed ? "PASS" : "FAIL")}  {cellResult.CellName}: {actual}");
                        }
                    }
                }
                else
                {
                    foreach (var input in await WorksheetLoader.LoadInputValuesAsync(inputDataPath))
                        worksheet.SetInputValue(input.Key, input.Value);

                    var take = throughSelectedCell ? selectedIndex + 1 : -1;
                    await foreach (var result in interpreter.ExecuteAsync(
                                       worksheet,
                                       uptToRow: take,
                                       yieldResultsForEachCell: true))
                    {
                        output.Add($"{result.CellName} = {result.DisplayOutput}");
                    }
                }

                setResults(output.ToArray());
                setStatus(testMode
                    ? $"Completed {output.Count(line => line.StartsWith("  ", StringComparison.Ordinal))} scenario checks"
                    : $"Ran {output.Count} formula cell(s)");
            }
            catch (Exception exception)
            {
                setResults([]);
                setStatus($"Run failed: {exception.Message}");
            }
        }

        var saveCommand = new Command
        {
            Label = "Save",
            Execute = () => _ = SaveWorksheetAsync(),
            Accelerator = Accelerator(
                global::Windows.System.VirtualKey.S,
                global::Windows.System.VirtualKeyModifiers.Control)
        };

        var toolbar = CommandBar(primaryCommands: new global::Microsoft.UI.Reactor.Core.AppBarItemBase[]
            {
                AppBarButton("Open", () => _ = OpenWorksheetAsync(), icon: "OpenFile"),
                AppBarButton(saveCommand),
                AppBarSeparator(),
                AppBarButton("Run all", () => _ = RunWorksheetAsync(false), icon: "Play"),
                AppBarButton("Run through selected", () => _ = RunWorksheetAsync(true), icon: "Forward"),
                AppBarSeparator(),
                AppBarButton("Add cell", () =>
                {
                    var cells = document.Cells.Select(cell =>
                        new WorkCell(cell.Id, cell.Name, cell.Formula, cell.Comments)).ToList();
                    cells.Add(new WorkCell(cells.Count == 0 ? 1 : cells.Max(cell => cell.Id) + 1,
                        $"Cell{cells.Count + 1}", "", ""));
                    SetWorksheet(new WorkSheet
                    {
                        Name = document.Name,
                        Variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase),
                        Cells = cells,
                        TestScenarios = document.TestScenarios
                    });
                    setSelectedIndex(cells.Count - 1);
                }, icon: "Add"),
                AppBarButton("Delete cell", () =>
                {
                    if (selectedIndex < 0 || selectedIndex >= document.Cells.Count) return;
                    var cells = document.Cells.Where((_, index) => index != selectedIndex)
                        .Select(cell => new WorkCell(cell.Id, cell.Name, cell.Formula, cell.Comments))
                        .ToList();
                    SetWorksheet(new WorkSheet
                    {
                        Name = document.Name,
                        Variables = new Dictionary<string, string>(document.Variables, StringComparer.OrdinalIgnoreCase),
                        Cells = cells,
                        TestScenarios = document.TestScenarios
                    });
                    setSelectedIndex(cells.Count == 0 ? -1 : Math.Min(selectedIndex, cells.Count - 1));
                }, icon: "Delete")
            })
            .Padding(12, 4)
            .Background(Theme.CardBackground);

        var cellItems = document.Cells.Select((cell, index) =>
            Button(
                    $"{index + 1:00}   {cell.Name}\n{(string.IsNullOrWhiteSpace(cell.Formula) ? "No formula" : cell.Formula)}",
                    () => setSelectedIndex(index))
                .HorizontalAlignment(global::Microsoft.UI.Xaml.HorizontalAlignment.Stretch)
                .Padding(12, 10)
                .Background(index == selectedIndex ? Theme.Accent : Theme.CardBackground)
                .CornerRadius(8)
                .WithKey(cell.Id.ToString())
            ).ToArray();

        var cellList = ScrollView(VStack(6, cellItems).Padding(12))
            .Flex(1, basis: 0);

        var variableRows = document.Variables.Select((variable, index) =>
        {
            variableNameDrafts.TryGetValue(variable.Key, out var draftName);
            draftName ??= variable.Key;
            return HStack(8,
                    TextBox(draftName, value =>
                    {
                        var drafts = new Dictionary<string, string>(
                            variableNameDrafts,
                            StringComparer.OrdinalIgnoreCase)
                        {
                            [variable.Key] = value
                        };
                        setVariableNameDrafts(drafts);
                    }, "Variable name")
                        .AutomationName($"Name for worksheet variable {variable.Key}")
                        .Width(280),
                    TextBox(variable.Value, value => UpdateVariableValue(variable.Key, value),
                            "Power Fx value")
                        .AutomationName($"Value for worksheet variable {variable.Key}")
                        .Width(520),
                    Button("Apply name", () => UpdateVariableName(variable.Key, draftName))
                        .IsEnabled(!string.Equals(draftName, variable.Key, StringComparison.Ordinal)),
                    Button("Remove", () => RemoveVariable(variable.Key)))
                .WithKey(index.ToString())
                .HorizontalAlignment(global::Microsoft.UI.Xaml.HorizontalAlignment.Stretch);
        }).ToArray();

        var variablesEditor = VStack(8,
                HStack(8,
                    TextBlock($"Worksheet variables ({document.Variables.Count})")
                        .FontSize(18)
                        .Bold(),
                    TextBlock("Power Fx values available to worksheet formulas")
                        .Foreground(Theme.SecondaryText)
                        .Flex(1, basis: 0),
                    Button("Add variable", AddVariable)),
                document.Variables.Count == 0
                    ? TextBlock("No variables defined.")
                        .Foreground(Theme.SecondaryText)
                    : ScrollView(VStack(6, variableRows)
                            .HorizontalAlignment(global::Microsoft.UI.Xaml.HorizontalAlignment.Stretch))
                        .Height(Math.Min(176, document.Variables.Count * 52)))
            .Padding(12, 8);

        var editor = selectedIndex >= 0 && selectedIndex < document.Cells.Count
            ? CellEditor.BuildCellEditor(document.Cells[selectedIndex], selectedIndex, UpdateCell, results)
            : VStack(12,
                    TextBlock("No formula entry selected").FontSize(20).Bold(),
                    TextBlock("Add a cell or choose an entry from the list to begin editing.")
                        .Foreground(Theme.SecondaryText))
                .Padding(24);

        var splitter = Border(Empty())
            .Width(8)
            .Background(Theme.SecondaryText)
            .OnPointerPressed((sender, args) =>
            {
                if (!GetCursorPos(out var cursorPosition))
                {
                    setStatus("The worksheet pane splitter could not begin dragging.");
                    return;
                }

                _isDraggingSplitter = true;
                _lastSplitterPositionX = cursorPosition.X;
                ((global::Microsoft.UI.Xaml.UIElement)sender).CapturePointer(args.Pointer);
            })
            .OnPointerMoved((_, _) =>
            {
                if (!_isDraggingSplitter) return;
                if (!GetCursorPos(out var cursorPosition)) return;

                var dpi = GetDpiForWindow(GetActiveWindow());
                var scale = dpi == 0 ? 1 : 96d / dpi;
                _splitterWidth = Math.Clamp(
                    _splitterWidth + (cursorPosition.X - _lastSplitterPositionX) * scale,
                    220,
                    520);
                _lastSplitterPositionX = cursorPosition.X;
                setLeftPanelWidth(_splitterWidth);
            })
            .OnPointerReleased((sender, args) =>
            {
                _isDraggingSplitter = false;
                ((global::Microsoft.UI.Xaml.UIElement)sender).ReleasePointerCapture(args.Pointer);
            });

        var workspace = HStack(0,
                Border(cellList)
                    .Width(leftPanelWidth)
                    .Background(Theme.CardBackground),
                splitter,
                ScrollView(editor).Flex(1, basis: 0))
            .Flex(1, basis: 0);

        var settings = VStack(10,
                HStack(8,
                    TextBlock("Worksheet").Width(88).Foreground(Theme.SecondaryText),
                    TextBox(document.Name, value => SetWorksheet(CopyWorksheet(document, name: value)),
                            "Worksheet name")
                        .AutomationName("Worksheet name")
                        .Flex(1, basis: 0),
                    TextBlock(filePath is null ? "Unsaved" : Path.GetFileName(filePath))
                        .Foreground(Theme.SecondaryText)),
                HStack(8,
                    TextBlock("Run options").Width(88).Foreground(Theme.SecondaryText),
                    ToggleSwitch(testMode, setTestMode),
                    TextBlock("Test mode"),
                    TextBox(inputDataPath ?? string.Empty, setInputDataPath, "Input JSON file (optional)")
                        .AutomationName("Input JSON path")
                        .Flex(1, basis: 0),
                    Button("Browse", () => _ = WorksheetLoader.PickInputFileAsync(setInputDataPath, setStatus)),
                    TextBox(scenario, setScenario, "Scenario (optional)")
                        .AutomationName("Scenario name")
                        .Width(220)),
                variablesEditor
            )
            .Padding(16)
            .Background(Theme.CardBackground);

        return FlexColumn(
                TitleBar("PuppyWorkbooks • Worksheet Studio").Flex(shrink: 0),
                toolbar.Flex(shrink: 0),
                settings.Flex(shrink: 0),
                workspace,
                TextBlock(status)
                    .Padding(12, 8)
                    .Foreground(Theme.SecondaryText)
                    .Flex(shrink: 0))
            .Backdrop(BackdropKind.Mica);
    }

    private static WorkSheet CopyWorksheet(WorkSheet worksheet, string? name = null) =>
        new()
        {
            Name = name ?? worksheet.Name,
            Variables = new Dictionary<string, string>(worksheet.Variables, StringComparer.OrdinalIgnoreCase),
            Cells = [.. worksheet.Cells.Select(cell =>
                new WorkCell(cell.Id, cell.Name, cell.Formula, cell.Comments))],
            TestScenarios = worksheet.TestScenarios
        };

    [DllImport("user32.dll")]
    public static extern nint GetActiveWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out App.Point position);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    private struct Point
    {
        public int X;
        public int Y;
    }

}