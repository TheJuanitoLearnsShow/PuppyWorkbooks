using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;

namespace PuppyWorkbooks.Integration.Engine;

public sealed class IntegrationRunner
{
    private readonly WorkbookInterpreter _interpreter = new();
    private readonly IntegrationRunnerOptions _options;
    private readonly MockManager _mockManager;
    private SecretManager? _secretManager;
    private TelemetryManager _telemetryManager = new TelemetryManager();

    public IntegrationRunner(IntegrationRunnerOptions? options = null)
    {
        _options = options ?? new();
        _mockManager = new MockManager(_options);
    }

    public async Task<IntegrationResult> RunAsync(IntegrationDefinition definition,
        CancellationToken cancellationToken = default)
    {
        _secretManager = new SecretManager(definition.SecretManager);
        using var integrationActivity = _telemetryManager.StartActivity(
            string.IsNullOrWhiteSpace(definition.Name) ? "Integration" : $"Integration:{definition.Name}",
            definition.TelemetryOptions,
            null);

        AssignMemoryProviderData(definition);
        AssignActionToMemoryProviders(definition);
        var firstStep = definition.Steps.FirstOrDefault();
        var input = firstStep as InputStep;
        await using var inputProvider = input is null ? null : CreateInputProvider(input);
        var createdOutputs = new List<IOutputProvider>();
        var outputProviderCache = new Dictionary<string, IOutputProvider>(StringComparer.OrdinalIgnoreCase);

        IOutputProvider GetOrCreateOutput(IntegrationStep rawStep, IntegrationRecord? record)
        {
            IntegrationStep bound = rawStep switch
            {
                OutputStep output => BindOutputStep(output, record),
                _ => throw new InvalidOperationException($"Unsupported output step type: {rawStep.GetType().Name}")
            };
            if (_mockManager.ShouldUseMock(bound))
            {
                var mockKey = $"mock:{bound.Id}";
                if (!outputProviderCache.TryGetValue(mockKey, out var mockProvider))
                {
                    mockProvider = new MockOutputProvider();
                    outputProviderCache[mockKey] = mockProvider;
                    createdOutputs.Add(mockProvider);
                }

                return mockProvider;
            }

            var cacheKey = GetOutputCacheKey(bound);
            if (!outputProviderCache.TryGetValue(cacheKey, out var provider))
            {
                provider = CreateOutput(bound);
                outputProviderCache[cacheKey] = provider;
                createdOutputs.Add(provider);
            }

            return provider;
        }

        try
        {
            var reduceSteps = GetReduceSteps(definition.Steps).ToList();
            var reduceStates = reduceSteps.ToDictionary(
                step => step,
                step => new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase));
            var deferOutput = reduceSteps.Count > 0;
            var firstReduceIndex = definition.Steps.FindIndex(step => step is ReduceStep);
            var deferredSteps = deferOutput
                ? definition.Steps.Where((step, index) => step is OutputStep ||
                                                          step is ExternalProviderStep && index > firstReduceIndex)
                    .ToList()
                : [];
            long read = 0, written = 0, excluded = 0;
            IntegrationRecord? final = null;
            var finalRecordsByGroup = new Dictionary<string, IntegrationRecord>(StringComparer.OrdinalIgnoreCase);
            var sortQueues = new Dictionary<int, List<PendingSortRecord>>();
            var isDebug = _options.Debug;
            var debugRows = isDebug ? new List<IntegrationDebugRow>() : null;

            foreach (var sortStep in definition.Steps.OfType<SortStep>())
            {
                if (string.IsNullOrWhiteSpace(sortStep.Field))
                    throw new InvalidOperationException($"Sort '{sortStep.Id}' requires a Field attribute.");
            }

            if (inputProvider is not null)
                await ProcessTopLevelInput(inputProvider);
            else
            {
                var initialRecord =
                    new IntegrationRecord(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase));
                var rowDebug = isDebug
                    ? new IntegrationDebugRow
                        { InputRow = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) }
                    : null;
                await ProcessStepsAsync(0, initialRecord, rowDebug, initialRecord);
            }

            await ProcessSortQueuesAsync();
            await ProcessDeferredOutput();

            return new IntegrationResult(read, written, excluded, final)
            {
                DebugData = debugRows
            };

            async Task ProcessDeferredOutput()
            {
                if (deferOutput && finalRecordsByGroup.Count > 0)
                {
                    foreach (var finalRecord in finalRecordsByGroup.Values)
                    {
                        final = finalRecord;
                        var records = new List<IntegrationRecord> { finalRecord };
                        for (var outputIndex = 0; outputIndex < deferredSteps.Count; outputIndex++)
                        {
                            var output = deferredSteps[outputIndex];
                            var nextRecords = new List<IntegrationRecord>();
                            foreach (var record in records)
                            await foreach (var outputRecord in output is ExternalProviderStep providerStep
                                               ? ProcessExternalProvider(providerStep, record)
                                               : ProcessOutput(output, record))
                                nextRecords.Add(outputRecord);
                            records = nextRecords;
                        }

                        if (records.Count > 0) final = records[^1];
                    }
                }
            }

            async Task ProcessSortQueuesAsync()
            {
                while (sortQueues.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var queued = sortQueues.OrderBy(queue => queue.Key).First();
                    sortQueues.Remove(queued.Key);
                    var sortStep = (SortStep)definition.Steps[queued.Key];
                    var records = queued.Value;
                    var priorReduceSteps = GetReduceSteps(definition.Steps.Take(queued.Key)).ToList();
                    if (priorReduceSteps.Count > 0)
                    {
                        records = records
                            .GroupBy(item => GetPipelineGroupKey(priorReduceSteps, item.Record),
                                StringComparer.OrdinalIgnoreCase)
                            .Select(group => group.Last())
                            .ToList();
                    }

                    foreach (var pending in ExecuteSortStep(sortStep, records))
                    {
                        var sortDebug = IntegrationDebugger.InitializeSortDebugStep(sortStep, isDebug,
                            pending.Record);
                        IntegrationDebugger.DebugWorksheetStep(sortDebug, pending.RowDebug);
                        await ProcessStepsAsync(queued.Key + 1, pending.Record, pending.RowDebug,
                            pending.SourceRecord);
                    }
                }
            }

            async IAsyncEnumerable<IntegrationRecord> ProcessOutput(IntegrationStep output, IntegrationRecord record)
            {
                var provider = GetOrCreateOutput(output, record);
                await foreach (var result in provider.IngestRowAsync(record, cancellationToken))
                {
                    var outputRecord = result;
                    if (provider is CsvOutputProvider or JsonOutputProvider or XmlOutputProvider)
                    {
                        outputRecord =
                            new IntegrationRecord(new Dictionary<string, object?>(record.Values,
                                StringComparer.OrdinalIgnoreCase));
                        outputRecord[output.Id + ".FilePath"] = result["FilePath"];
                        outputRecord[output.Id + ".LineNumber"] = result["LineNumber"];
                    }

                    var status = provider.LastOutputStatus;
                    if (status is not null)
                    {
                        outputRecord[output.Id + ".Status"] = status.Succeeded;
                        outputRecord[output.Id + ".StatusMessage"] = status.Message;
                        outputRecord[output.Id + ".AffectedRows"] = status.AffectedRows;
                        written += status.AffectedRows;
                    }

                    yield return outputRecord;
                }
            }

            async IAsyncEnumerable<IntegrationRecord> ProcessExternalProvider(ExternalProviderStep step,
                IntegrationRecord record)
            {
                var boundStep = BindExternalProviderStep(step, record);
                var isOutput = IsExternalOutput(boundStep);
                await using var provider = CreateExternalProvider(boundStep);
                await foreach (var result in provider.IngestRowAsync(record, cancellationToken))
                {
                    var values = new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase);
                    foreach (var value in result.Values)
                        values[value.Key] = value.Value;
                    var outputRecord = new IntegrationRecord(values);
                    if (ReferenceEquals(step, firstStep))
                    {
                        read++;
                        _telemetryManager.ApplyTelemetryFields(integrationActivity, outputRecord,
                            definition.TelemetryOptions);
                    }

                    var status = provider.LastOutputStatus;
                    if (isOutput && status is not null)
                    {
                        outputRecord[step.Id + ".Status"] = status.Succeeded;
                        outputRecord[step.Id + ".StatusMessage"] = status.Message;
                        outputRecord[step.Id + ".AffectedRows"] = status.AffectedRows;
                        written += status.AffectedRows;
                    }

                    yield return outputRecord;
                }
            }

            async Task ProcessTopLevelInput(IInputProvider provider)
            {
                await foreach (var sourceRecord in provider.IngestRowAsync(cancellationToken: cancellationToken))
                {
                    read++;
                    _telemetryManager.ApplyTelemetryFields(integrationActivity, sourceRecord,
                        definition.TelemetryOptions);
                    var rowDebug = isDebug
                        ? new IntegrationDebugRow
                        {
                            InputRow = new Dictionary<string, object?>(sourceRecord.Values,
                                StringComparer.OrdinalIgnoreCase)
                        }
                        : null;
                    await ProcessStepsAsync(0, sourceRecord, rowDebug, sourceRecord);
                }
            }

            async Task ProcessStepsAsync(int stepIndex, IntegrationRecord record, IntegrationDebugRow? rowDebug,
                IntegrationRecord sourceRecord)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (stepIndex >= definition.Steps.Count)
                {
                    final = record;
                    if (deferOutput)
                    {
                        var pipelineKey = GetPipelineGroupKey(reduceSteps, record);
                        finalRecordsByGroup[pipelineKey] = record;
                    }

                    if (rowDebug is not null) debugRows!.Add(rowDebug);
                    return;
                }

                var step = definition.Steps[stepIndex];
                using var stepActivity = _telemetryManager.StartActivity(step, record);
                switch (step)
                {
                    case InputStep inputStep when ReferenceEquals(inputStep, input):
                        IntegrationDebugger.DebugInputStep(rowDebug, inputStep, record);
                        await ProcessStepsAsync(stepIndex + 1, record, rowDebug, sourceRecord);
                        break;

                    case InputStep inputStep:
                        await ProcessChildInputProvider(cancellationToken, inputStep, record, rowDebug, stepIndex,
                            sourceRecord);
                        break;

                    case ExternalProviderStep providerStep when deferredSteps.Contains(providerStep):
                        await ProcessStepsAsync(stepIndex + 1, record, rowDebug, sourceRecord);
                        break;

                    case ExternalProviderStep providerStep:
                        IntegrationDebugger.DebugExternalDataStep(rowDebug, providerStep, record);
                        await foreach (var providerRecord in ProcessExternalProvider(providerStep, record))
                            await ProcessStepsAsync(stepIndex + 1, providerRecord, CloneDebugRow(rowDebug),
                                sourceRecord);
                        break;

                    case MapStep map:
                        var (mapRecord, mapDebug) = await ExecuteMapStep(map, record, isDebug, cancellationToken);
                        IntegrationDebugger.DebugWorksheetStep(mapDebug, rowDebug);
                        await ProcessStepsAsync(stepIndex + 1, mapRecord, rowDebug, sourceRecord);
                        break;

                    case FilterStep filter:
                        var (keepFilter, filterDebug) =
                            await ExecuteFilterStep(filter, record, isDebug, cancellationToken);
                        IntegrationDebugger.DebugWorksheetStep(filterDebug, rowDebug);
                        if (!keepFilter)
                        {
                            excluded++;
                            if (deferOutput)
                            {
                                var pipelineKey = GetPipelineGroupKey(reduceSteps, record);
                                finalRecordsByGroup.Remove(pipelineKey);
                            }

                            if (rowDebug is not null) debugRows!.Add(rowDebug);
                            return;
                        }

                        await ProcessStepsAsync(stepIndex + 1, record, rowDebug, sourceRecord);
                        break;

                    case ReduceStep reduce:
                        var groupKey = GetGroupKey(reduce, record);
                        var statesForStep = reduceStates[reduce];
                        if (!statesForStep.TryGetValue(groupKey, out var currentState))
                        {
                            currentState = ValueBinder.ParseInitialState(reduce.InitialStateJson);
                        }

                        var (reduceRecord, nextState, reduceDebug) =
                            await ExecuteReduceStep(reduce, record, currentState, isDebug, cancellationToken);
                        statesForStep[groupKey] = nextState;
                        IntegrationDebugger.DebugWorksheetStep(reduceDebug, rowDebug);
                        await ProcessStepsAsync(stepIndex + 1, reduceRecord, rowDebug, sourceRecord);
                        break;

                    case SortStep sort:
                        if (!sortQueues.TryGetValue(stepIndex, out var sortRecords))
                        {
                            sortRecords = [];
                            sortQueues[stepIndex] = sortRecords;
                        }

                        sortRecords.Add(new PendingSortRecord(record, rowDebug, sourceRecord));
                        break;

                    case SwitchStep @switch:
                        var (switchRecords, switchExcluded, switchDebug) = await ExecuteSwitchStep(@switch, record,
                            reduceStates, isDebug, cancellationToken, affectedRows => written += affectedRows);
                        if (switchExcluded)
                        {
                            excluded++;
                            if (deferOutput)
                            {
                                var pipelineKey = GetPipelineGroupKey(reduceSteps, record);
                                finalRecordsByGroup.Remove(pipelineKey);
                            }

                            if (rowDebug is not null) debugRows!.Add(rowDebug);
                            return;
                        }

                        var firstSwitchRecord = true;
                        foreach (var switchRecord in switchRecords)
                        {
                            var switchRowDebug = firstSwitchRecord ? rowDebug : CloneDebugRow(rowDebug);
                            firstSwitchRecord = false;
                            IntegrationDebugger.DebugWorksheetStep(switchDebug, switchRowDebug);
                            await ProcessStepsAsync(stepIndex + 1, switchRecord, switchRowDebug, sourceRecord);
                        }

                        break;

                    case RunIntegrationStep runIntegration:
                        await ExecuteRunIntegrationStep(runIntegration, record, definition.SourceDirectory,
                            cancellationToken);
                        await ProcessStepsAsync(stepIndex + 1, record, rowDebug, sourceRecord);
                        break;

                    case OutputStep output when !deferOutput:
                        IntegrationDebugger.DebugOutputStep(rowDebug, output, record);
                        await foreach (var outputRecord in ProcessOutput(output, record))
                            await ProcessStepsAsync(stepIndex + 1, outputRecord, CloneDebugRow(rowDebug), sourceRecord);
                        break;

                    case OutputStep output when deferOutput:
                        IntegrationDebugger.DebugOutputStep(rowDebug, output, record);
                        await ProcessStepsAsync(stepIndex + 1, record, rowDebug, sourceRecord);
                        break;
                }
            }

            async Task ProcessChildInputProvider(CancellationToken cancellationToken2, IntegrationStep inputStep,
                IntegrationRecord record, IntegrationDebugRow? rowDebug, int stepIndex, IntegrationRecord sourceRecord)
            {
                await using var provider = CreateInputProvider(inputStep, record);
                await foreach (var providerRecord in provider.IngestRowAsync(record, cancellationToken2))
                {
                    var merged = new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase);
                    foreach (var field in providerRecord.Values)
                        merged[field.Key] = field.Value;
                    var combinedRecord = new IntegrationRecord(merged);
                    var childDebug = CloneDebugRow(rowDebug);
                    IntegrationDebugger.DebugInputStep(childDebug, inputStep, combinedRecord);
                    await ProcessStepsAsync(stepIndex + 1, combinedRecord, childDebug, sourceRecord);
                }
            }
        }
        finally
        {
            foreach (var output in createdOutputs) await output.DisposeAsync();
        }
    }

    private void AssignMemoryProviderData(IntegrationDefinition definition)
    {
        var inputData = _options.InputData;
        if (inputData is null) return;
        var providerStep = definition.Steps.OfType<MemoryProviderStep>().FirstOrDefault();
        if (providerStep is not null) providerStep.Data = inputData;
    }

    private async Task ExecuteRunIntegrationStep(RunIntegrationStep step, IntegrationRecord record,
        string? parentDirectory, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(step.FilePath))
            throw new InvalidOperationException($"RunIntegration '{step.Id}' requires a FilePath attribute.");

        var path = ResolveValue(step.FilePath, record);
        var fullPath = Path.IsPathRooted(path)
            ? path
            : Path.Combine(parentDirectory ?? Directory.GetCurrentDirectory(), path);
        fullPath = Path.GetFullPath(fullPath);

        if (!File.Exists(fullPath))
            throw new FileNotFoundException($"Integration file '{path}' was not found.", fullPath);

        object? inputData;
        if (string.IsNullOrWhiteSpace(step.FromField))
        {
            inputData = record.Values;
        }
        else if (!record.Values.TryGetValue(step.FromField, out var fieldValue))
        {
            throw new InvalidOperationException(
                $"RunIntegration '{step.Id}' references missing input field '{step.FromField}'.");
        }
        else
        {
            inputData = fieldValue;
        }

        var childDefinition = new IntegrationXmlSerializer().DeserializeFile(fullPath);
        var childRunner = new IntegrationRunner(CreateChildRunnerOptions(inputData));
        await childRunner.RunAsync(childDefinition, cancellationToken);
    }

    private IntegrationRunnerOptions CreateChildRunnerOptions(object? inputData) => new()
    {
        ConnectionFactory = _options.ConnectionFactory,
        HttpClientFactory = _options.HttpClientFactory,
        Debug = _options.Debug,
        UseMockDataForSteps = _options.UseMockDataForSteps,
        Scenario = _options.Scenario,
        InputData = inputData,
        Action = _options.Action
    };

    private void AssignActionToMemoryProviders(IntegrationDefinition definition)
    {
        var outputAction = _options.Action ?? _options.OutputAction;
        if (outputAction is null) return;
        var providerStep = definition.Steps.OfType<MemoryProviderStep>().LastOrDefault();
        if (providerStep is not null &&
            (providerStep.Data is null || definition.Steps.IndexOf(providerStep) > 0))
            providerStep.Action ??= outputAction;
    }


    private IInputProvider CreateInputProvider(IntegrationStep step, IntegrationRecord? inputRecord = null)
    {
        return step is InputStep inputStep
            ? CreateInput(inputStep, inputRecord)
            : throw new InvalidOperationException($"Unsupported input step type: {step.GetType().Name}");
    }


    private IInputProvider CreateInput(InputStep step, IntegrationRecord? inputRecord = null)
    {
        if (inputRecord is not null)
            step = BindInputStep(step, inputRecord);

        if (_mockManager.ShouldUseMock(step))
        {
            return _mockManager.CreateMockInput(step);
        }

        return step switch
        {
            CsvInputProviderOptions csv when !string.IsNullOrWhiteSpace(csv.FilePath) => new CsvInputProvider(
                csv.FilePath, csv.Separator, csv.HasHeaderRecord),
            JsonInputProviderOptions json when !string.IsNullOrWhiteSpace(json.FilePath) => JsonInputProvider.FromFile(
                json.FilePath, json.JsonPath),
            XmlInputProviderOptions xml when !string.IsNullOrWhiteSpace(xml.FilePath) => new XmlInputProvider(
                xml.FilePath, xml.XmlItemElement),
            FileSystemInputProviderOptions fs when !string.IsNullOrWhiteSpace(fs.FilePath) => new
                FileSystemInputProvider(fs.FilePath, fs.AddFileSizeField, fs.AddCreatedOnDate,
                    fs.AddLastModifiedDateField),
            ServiceBusInputProviderOptions serviceBus
                when !string.IsNullOrWhiteSpace(serviceBus.ConnectionString)
                     && !string.IsNullOrWhiteSpace(serviceBus.TopicName)
                     && !string.IsNullOrWhiteSpace(serviceBus.SubscriptionName)
                => new ServiceBusInputProvider(serviceBus),
            ServiceBusInputProviderOptions => throw new InvalidOperationException(
                "Service Bus input requires a connection string, topic name, and subscription name."),
            _ => throw new InvalidOperationException("Input provider configuration is missing or unsupported.")
        };
    }

    private string ResolveFieldOrValue(string staticValue, string fromField, IntegrationRecord? inputRecord)
    {
        return ValueBinder.ResolveFieldOrValue(staticValue, fromField, inputRecord, _secretManager);
    }

    private string ResolveValue(string value, IntegrationRecord? inputRecord = null)
    {
        return ValueBinder.ResolveValue(value, inputRecord, _secretManager);
    }

    private InputStep BindInputStep(InputStep step, IntegrationRecord? inputRecord)
    {
        InputStep bound = step switch
        {
            CsvInputProviderOptions csv => new CsvInputStep
            {
                FilePath = ResolveFieldOrValue(csv.FilePath, csv.FilePathFromField, inputRecord),
                FilePathFromField = csv.FilePathFromField
            },
            ServiceBusInputProviderOptions serviceBus => new ServiceBusInputStep
            {
                ConnectionString = ResolveFieldOrValue(serviceBus.ConnectionString,
                    serviceBus.ConnectionStringFromField, inputRecord),
                ConnectionStringFromField = serviceBus.ConnectionStringFromField,
                TopicName = ResolveFieldOrValue(serviceBus.TopicName, serviceBus.TopicNameFromField, inputRecord),
                TopicNameFromField = serviceBus.TopicNameFromField,
                SubscriptionName = ResolveFieldOrValue(serviceBus.SubscriptionName,
                    serviceBus.SubscriptionNameFromField, inputRecord),
                SubscriptionNameFromField = serviceBus.SubscriptionNameFromField
            },
            JsonInputProviderOptions json => new JsonInputStep
            {
                FilePath = ResolveFieldOrValue(json.FilePath, json.FilePathFromField, inputRecord),
                FilePathFromField = json.FilePathFromField,
                JsonPath = ResolveFieldOrValue(json.JsonPath, json.JsonPathFromField, inputRecord),
                JsonPathFromField = json.JsonPathFromField
            },
            XmlInputProviderOptions xml => new XmlInputStep
            {
                FilePath = ResolveFieldOrValue(xml.FilePath, xml.FilePathFromField, inputRecord),
                FilePathFromField = xml.FilePathFromField,
                XmlItemElement = ResolveFieldOrValue(xml.XmlItemElement, xml.XmlItemElementFromField, inputRecord),
                XmlItemElementFromField = xml.XmlItemElementFromField
            },
            FileSystemInputProviderOptions fs => new FileSystemInputStep
            {
                FilePath = ResolveFieldOrValue(fs.FilePath, fs.FilePathFromField, inputRecord),
                FilePathFromField = fs.FilePathFromField,
                AddFileSizeField = fs.AddFileSizeField,
                AddCreatedOnDate = fs.AddCreatedOnDate,
                AddLastModifiedDateField = fs.AddLastModifiedDateField
            },
            _ => throw new InvalidOperationException($"Unsupported input step type: {step.GetType().Name}")
        };

        bound.Id = step.Id;
        bound.MockCsvFilePath = ResolveValue(step.MockCsvFilePath, inputRecord);
        bound.MockCsv = ResolveValue(step.MockCsv, inputRecord);
        bound.MockData = ResolveValue(step.MockData, inputRecord);

        foreach (var (name, source) in step.MockDataSources)
        {
            bound.MockDataSources[name] = new MockDataSource
            {
                Name = source.Name,
                FilePath = ResolveValue(source.FilePath, inputRecord),
                Content = ResolveValue(source.Content, inputRecord)
            };
        }

        return bound;
    }

    private OutputStep BindOutputStep(OutputStep step, IntegrationRecord? inputRecord)
    {
        OutputStep bound = step switch
        {
            CsvOutputProviderOptions csv => new CsvOutputStep
            {
                FilePath = ResolveFieldOrValue(csv.FilePath, csv.FilePathFromField, inputRecord),
                FilePathFromField = csv.FilePathFromField
            },
            JsonOutputProviderOptions json => new JsonOutputStep
            {
                FilePath = ResolveFieldOrValue(json.FilePath, json.FilePathFromField, inputRecord),
                FilePathFromField = json.FilePathFromField
            },
            XmlOutputProviderOptions xml => new XmlOutputStep
            {
                FilePath = ResolveFieldOrValue(xml.FilePath, xml.FilePathFromField, inputRecord),
                FilePathFromField = xml.FilePathFromField,
                XmlRootElement = ResolveFieldOrValue(xml.XmlRootElement, xml.XmlRootElementFromField, inputRecord),
                XmlRootElementFromField = xml.XmlRootElementFromField,
                XmlRecordElement =
                    ResolveFieldOrValue(xml.XmlRecordElement, xml.XmlRecordElementFromField, inputRecord),
                XmlRecordElementFromField = xml.XmlRecordElementFromField
            },
            _ => throw new InvalidOperationException($"Unsupported output step type: {step.GetType().Name}")
        };

        bound.Id = step.Id;
        return bound;
    }

    private ExternalProviderStep BindExternalProviderStep(ExternalProviderStep step, IntegrationRecord? inputRecord)
    {
        ExternalProviderStep bound = step switch
        {
            SqlProviderStep sql => new SqlProviderStep
            {
                ConnectionString =
                    ResolveFieldOrValue(sql.ConnectionString, sql.ConnectionStringFromField, inputRecord),
                ConnectionStringFromField = sql.ConnectionStringFromField,
                TableName = ResolveFieldOrValue(sql.TableName, sql.TableNameFromField, inputRecord),
                TableNameFromField = sql.TableNameFromField,
                Query = ResolveFieldOrValue(sql.Query, sql.QueryFromField, inputRecord),
                QueryFromField = sql.QueryFromField,
                CommandType = sql.CommandType,
                SqlParams = sql.SqlParams
            },
            HttpProviderStep http => new HttpProviderStep
            {
                HttpConfiguration = http.HttpConfiguration,
                Endpoint = ResolveFieldOrValue(http.Endpoint, http.EndpointFromField, inputRecord),
                EndpointFromField = http.EndpointFromField,
                HttpMethod = ResolveValue(string.IsNullOrWhiteSpace(http.HttpMethod) ? "GET" : http.HttpMethod,
                    inputRecord),
                JsonPath = ResolveFieldOrValue(http.JsonPath, http.JsonPathFromField, inputRecord),
                JsonPathFromField = http.JsonPathFromField,
                PayloadFormat = http.PayloadFormat,
                ResolvedHttpConfiguration = BindHttpConfiguration(http.ResolvedHttpConfiguration, inputRecord)
            },
            MemoryProviderStep memory => new MemoryProviderStep
            {
                Data = memory.Data,
                Action = memory.Action
            },
            _ => throw new InvalidOperationException($"Unsupported external provider step type: {step.GetType().Name}")
        };

        bound.Id = step.Id;
        bound.MockCsvFilePath = ResolveValue(step.MockCsvFilePath, inputRecord);
        bound.MockCsv = ResolveValue(step.MockCsv, inputRecord);
        bound.MockData = ResolveValue(step.MockData, inputRecord);
        foreach (var (name, source) in step.MockDataSources)
        {
            bound.MockDataSources[name] = new MockDataSource
            {
                Name = source.Name,
                FilePath = ResolveValue(source.FilePath, inputRecord),
                Content = ResolveValue(source.Content, inputRecord)
            };
        }

        return bound;
    }

    private IExternalDataStep CreateExternalProvider(ExternalProviderStep step)
    {
        if (_mockManager.ShouldUseMock(step))
            return IsExternalOutput(step) ? new MockOutputProvider() : _mockManager.CreateMockInput(step);

        return step switch
        {
            SqlProviderStep sql when _options.ConnectionFactory is not null =>
                new SqlProvider(_options.ConnectionFactory(sql.ConnectionString), sql.TableName, sql.Query,
                    sql.CommandType, sql.SqlParams),
            HttpProviderStep http when http.ResolvedHttpConfiguration is not null =>
                new HttpProvider(http.ResolvedHttpConfiguration, http.Endpoint, http.HttpMethod, http.JsonPath,
                    http.PayloadFormat, _options.HttpClientFactory),
            MemoryProviderStep memory => new MemoryProvider(memory.Data, memory.Action),
            SqlProviderStep => throw new InvalidOperationException("SQL provider requires ConnectionFactory."),
            HttpProviderStep => throw new InvalidOperationException(
                "HTTP provider requires a resolved HTTP configuration."),
            _ => throw new InvalidOperationException("External provider configuration is missing or unsupported.")
        };
    }

    private static bool IsExternalOutput(ExternalProviderStep step) => step switch
    {
        SqlProviderStep sql => !string.IsNullOrWhiteSpace(sql.TableName) ||
                               (sql.CommandType == SqlCommandType.StoredProcedure &&
                                !string.IsNullOrWhiteSpace(sql.Query)) ||
                               sql.Query.TrimStart().StartsWith("INSERT ", StringComparison.OrdinalIgnoreCase) ||
                               sql.Query.TrimStart().StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase) ||
                               sql.Query.TrimStart().StartsWith("DELETE ", StringComparison.OrdinalIgnoreCase) ||
                               sql.Query.TrimStart().StartsWith("MERGE ", StringComparison.OrdinalIgnoreCase),
        HttpProviderStep http => !string.IsNullOrWhiteSpace(http.HttpMethod) &&
                                 !http.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                                 !http.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase),
        MemoryProviderStep memory => memory.Data is null || memory.Action is not null,
        _ => false
    };

    private HttpProviderSettings? BindHttpConfiguration(HttpProviderSettings? settings, IntegrationRecord? inputRecord)
    {
        if (settings is null) return null;
        return new HttpProviderSettings
        {
            Name = settings.Name,
            BaseUrl = ResolveFieldOrValue(settings.BaseUrl, settings.BaseUrlFromField, inputRecord),
            BaseUrlFromField = settings.BaseUrlFromField,
            HttpClientName = ResolveValue(settings.HttpClientName, inputRecord),
            OAuthClientId = ResolveFieldOrValue(settings.OAuthClientId, settings.OAuthClientIdFromField, inputRecord),
            OAuthClientIdFromField = settings.OAuthClientIdFromField,
            OAuthClientSecret = ResolveFieldOrValue(settings.OAuthClientSecret, settings.OAuthClientSecretFromField,
                inputRecord),
            OAuthClientSecretFromField = settings.OAuthClientSecretFromField,
            OAuthScope = ResolveFieldOrValue(settings.OAuthScope, settings.OAuthScopeFromField, inputRecord),
            OAuthScopeFromField = settings.OAuthScopeFromField,
            OAuthTokenUrl = ResolveFieldOrValue(settings.OAuthTokenUrl, settings.OAuthTokenUrlFromField, inputRecord),
            OAuthTokenUrlFromField = settings.OAuthTokenUrlFromField,
            OAuthHttpClientName = ResolveValue(settings.OAuthHttpClientName, inputRecord),
            ClientCertificateThumbprint = ResolveFieldOrValue(settings.ClientCertificateThumbprint,
                settings.ClientCertificateThumbprintFromField, inputRecord),
            ClientCertificateThumbprintFromField = settings.ClientCertificateThumbprintFromField,
            Headers = settings.Headers.Select(header => new HttpHeader
            {
                Name = ResolveValue(header.Name, inputRecord),
                Value = ResolveFieldOrValue(header.Value, header.ValueFromField, inputRecord),
                ValueFromField = header.ValueFromField
            }).ToList()
        };
    }

    private static string GetOutputCacheKey(IntegrationStep step) => step switch
    {
        CsvOutputProviderOptions csv => $"csv:{csv.Id}:{csv.FilePath}",
        JsonOutputProviderOptions json => $"json:{json.Id}:{json.FilePath}",
        XmlOutputProviderOptions xml => $"xml:{xml.Id}:{xml.FilePath}:{xml.XmlRootElement}:{xml.XmlRecordElement}",
        _ => $"{step.GetType().Name}:{step.Id}"
    };


    private static IntegrationDebugRow? CloneDebugRow(IntegrationDebugRow? rowDebug)
    {
        if (rowDebug is null) return null;
        return new IntegrationDebugRow
        {
            InputRow = new Dictionary<string, object?>(rowDebug.InputRow, StringComparer.OrdinalIgnoreCase),
            Steps = [.. rowDebug.Steps]
        };
    }

    private IOutputProvider CreateOutput(IntegrationStep step)
    {
        if (_mockManager.ShouldUseMock(step))
        {
            return new MockOutputProvider();
        }

        return step switch
        {
            CsvOutputProviderOptions csv when !string.IsNullOrWhiteSpace(csv.FilePath) => new CsvOutputProvider(
                csv.FilePath),
            JsonOutputProviderOptions json when !string.IsNullOrWhiteSpace(json.FilePath) => new JsonOutputProvider(
                json.FilePath),
            XmlOutputProviderOptions xml when !string.IsNullOrWhiteSpace(xml.FilePath) => new XmlOutputProvider(
                xml.FilePath, xml.XmlRootElement, xml.XmlRecordElement),
            _ => throw new InvalidOperationException("Output provider configuration is missing or unsupported.")
        };
    }


    private async Task<(IntegrationRecord Record, IntegrationStepDebug? Debug)> ExecuteMapStep(
        MapStep step,
        IntegrationRecord record,
        bool isDebug,
        CancellationToken token)
    {
        var values = await EvaluateCells(step.Worksheet, record, token);
        var stepDebug = isDebug
            ? new IntegrationStepDebug
            {
                Id = step.Id,
                StepType = "Map",
                Cells = values
            }
            : null;
        return (new IntegrationRecord(values), stepDebug);
    }

    private async Task<(bool ShouldKeepRecord, IntegrationStepDebug? Debug)> ExecuteFilterStep(
        FilterStep step,
        IntegrationRecord record,
        bool isDebug,
        CancellationToken token)
    {
        var values = await EvaluateCells(step.Worksheet, record, token);
        var stepDebug = IntegrationDebugger.InitializeFilterDebug(step, isDebug, values);
        var last = values.Values.LastOrDefault();
        var keep = ValueBinder.ToBoolean(last);
        var shouldKeep = step.KeepWhenTrue ? keep : !keep;
        return (shouldKeep, stepDebug);
    }

    private async Task<(IntegrationRecord Record, object? State, IntegrationStepDebug? Debug)> ExecuteReduceStep(
        ReduceStep step,
        IntegrationRecord record,
        object? state,
        bool isDebug,
        CancellationToken token)
    {
        var values = await EvaluateCells(step.Worksheet, record, token,
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["State"] = state });
        var stepDebug = IntegrationDebugger.InitializeReduceDebugStep(step, isDebug, values);
        var next = values.TryGetValue(step.OutputField, out var fieldVal)
            ? fieldVal
            : values.Values.LastOrDefault();
        var recordResult = ValueBinder.CreateStateRecord(step.OutputField, next);
        if (!string.IsNullOrWhiteSpace(step.GroupByField))
        {
            if (record.Values.TryGetValue(step.GroupByField, out var groupVal) &&
                !recordResult.Values.ContainsKey(step.GroupByField))
            {
                recordResult[step.GroupByField] = groupVal;
            }
        }

        return (recordResult, next, stepDebug);
    }

    private static List<PendingSortRecord> ExecuteSortStep(SortStep step, List<PendingSortRecord> records)
    {
        foreach (var pending in records)
        {
            if (!TryGetSortValue(pending.Record, step.Field, out _))
                throw new InvalidOperationException(
                    $"Sort '{step.Id}' references missing field '{step.Field}'.");
        }

        var sorted = step.Descending
            ? records.OrderByDescending(pending => GetSortValue(pending.Record, step.Field), SortValueComparer.Instance)
            : records.OrderBy(pending => GetSortValue(pending.Record, step.Field), SortValueComparer.Instance);
        return sorted.ToList();
    }

    private static object? GetSortValue(IntegrationRecord record, string fieldName)
    {
        TryGetSortValue(record, fieldName, out var value);
        return value;
    }

    private static bool TryGetSortValue(IntegrationRecord record, string fieldName, out object? value)
    {
        foreach (var field in record.Values)
        {
            if (!string.Equals(field.Key, fieldName, StringComparison.OrdinalIgnoreCase)) continue;
            value = field.Value;
            return true;
        }

        value = null;
        return false;
    }

    private async Task<(List<IntegrationRecord> Records, bool Excluded, IntegrationStepDebug? Debug)> ExecuteSwitchStep(
        SwitchStep step,
        IntegrationRecord record,
        Dictionary<ReduceStep, Dictionary<string, object?>> reduceStates,
        bool isDebug,
        CancellationToken token,
        Action<int> addWritten)
    {
        var values = await EvaluateCells(step.Worksheet, record, token);
        var switchDebug = IntegrationDebugger.InitializeSwitchStepDebug(step, isDebug, values);
        var records = new List<IntegrationRecord> { record };

        foreach (var branch in step.Branches)
        {
            if (string.IsNullOrWhiteSpace(branch.WorkCell))
                throw new InvalidOperationException($"Switch '{step.Id}' has a branch without a WorkCell attribute.");
            if (!values.TryGetValue(branch.WorkCell, out var value))
                throw new InvalidOperationException(
                    $"Switch '{step.Id}' does not contain a worksheet cell named '{branch.WorkCell}'.");

            var conditionMet = ValueBinder.ToBoolean(value);
            var branchDebug = IntegrationDebugger.IntegrationBranchDebug(isDebug, branch, conditionMet, switchDebug);
            if (!conditionMet) continue;

            foreach (var branchStep in branch.Steps)
            {
                token.ThrowIfCancellationRequested();
                var nextRecords = new List<IntegrationRecord>();
                foreach (var branchRecord in records)
                {
                    switch (branchStep)
                    {
                        case MapStep map:
                            var (mapRecord, mapDebug) = await ExecuteMapStep(map, branchRecord, isDebug, token);
                            nextRecords.Add(mapRecord);
                            branchDebug?.AddStep(mapDebug);
                            break;

                        case FilterStep filter:
                            var (keepFilter, filterDebug) =
                                await ExecuteFilterStep(filter, branchRecord, isDebug, token);
                            branchDebug?.AddStep(filterDebug);
                            if (keepFilter) nextRecords.Add(branchRecord);
                            break;

                        case ReduceStep reduce:
                            var branchGroupKey = GetGroupKey(reduce, branchRecord);
                            var branchStatesForStep = reduceStates[reduce];
                            if (!branchStatesForStep.TryGetValue(branchGroupKey, out var currentBranchState))
                                currentBranchState = ValueBinder.ParseInitialState(reduce.InitialStateJson);
                            var (reduceRecord, newState, reduceDebug) = await ExecuteReduceStep(reduce,
                                branchRecord, currentBranchState, isDebug, token);
                            branchStatesForStep[branchGroupKey] = newState;
                            nextRecords.Add(reduceRecord);
                            branchDebug?.AddStep(reduceDebug);
                            break;

                        case SwitchStep nested:
                            var (nestedRecords, nestedExcluded, nestedDebug) = await ExecuteSwitchStep(nested,
                                branchRecord, reduceStates, isDebug, token, addWritten);
                            branchDebug?.AddStep(nestedDebug);
                            if (!nestedExcluded) nextRecords.AddRange(nestedRecords);
                            break;

                        case ExternalProviderStep providerStep:
                            var boundStep = BindExternalProviderStep(providerStep, branchRecord);
                            var isOutput = IsExternalOutput(boundStep);
                            await using (var provider = CreateExternalProvider(boundStep))
                            {
                                await foreach (var providerRecord in provider.IngestRowAsync(branchRecord, token))
                                {
                                    var mergedValues = new Dictionary<string, object?>(branchRecord.Values,
                                        StringComparer.OrdinalIgnoreCase);
                                    foreach (var field in providerRecord.Values)
                                        mergedValues[field.Key] = field.Value;
                                    var mergedRecord = new IntegrationRecord(mergedValues);
                                    var status = provider.LastOutputStatus;
                                    if (isOutput && status is not null)
                                    {
                                        mergedRecord[providerStep.Id + ".Status"] = status.Succeeded;
                                        mergedRecord[providerStep.Id + ".StatusMessage"] = status.Message;
                                        mergedRecord[providerStep.Id + ".AffectedRows"] = status.AffectedRows;
                                        addWritten(status.AffectedRows);
                                    }

                                    nextRecords.Add(mergedRecord);
                                    branchDebug?.AddStep(new IntegrationStepDebug
                                    {
                                        Id = providerStep.Id,
                                        StepType = providerStep.GetType().Name.Replace("Step", string.Empty,
                                            StringComparison.Ordinal),
                                        Cells = new Dictionary<string, object?>(mergedRecord.Values,
                                            StringComparer.OrdinalIgnoreCase)
                                    });
                                }
                            }

                            break;

                        case InputStep or OutputStep:
                            throw new InvalidOperationException(
                                "File input and output steps are not valid inside a switch branch.");
                    }
                }

                records = nextRecords;
                if (records.Count == 0) return (records, true, switchDebug);
            }
        }

        return (records, false, switchDebug);
    }

    private static string GetGroupKey(ReduceStep step, IntegrationRecord record)
    {
        if (string.IsNullOrWhiteSpace(step.GroupByField)) return string.Empty;
        return record.Values.TryGetValue(step.GroupByField, out var groupVal)
            ? ValueBinder.FormatInputValue(groupVal)
            : string.Empty;
    }

    private static string GetPipelineGroupKey(IEnumerable<ReduceStep> reduceSteps, IntegrationRecord record)
    {
        var grouped = reduceSteps.Where(s => !string.IsNullOrWhiteSpace(s.GroupByField)).ToList();
        if (grouped.Count == 0) return string.Empty;
        return string.Join("|", grouped.Select(s =>
            record.Values.TryGetValue(s.GroupByField!, out var v) ? ValueBinder.FormatInputValue(v) : string.Empty));
    }

    private static IEnumerable<ReduceStep> GetReduceSteps(IEnumerable<IntegrationStep> steps)
    {
        foreach (var step in steps)
        {
            if (step is ReduceStep reduce) yield return reduce;
            if (step is SwitchStep @switch)
                foreach (var branch in @switch.Branches)
                foreach (var nested in GetReduceSteps(branch.Steps))
                    yield return nested;
        }
    }

    private async Task<Dictionary<string, object?>> EvaluateCells(WorkSheet? worksheet,
        IntegrationRecord record, CancellationToken token,
        IReadOnlyDictionary<string, object?>? additionalBindings = null)
    {
        if (worksheet is null) throw new InvalidOperationException("A worksheet is required for this step.");
        var outputCells = worksheet.Cells
            .Where(c => !string.IsNullOrWhiteSpace(c.Formula))
            .ToList();
        var copy = new WorkSheet
        {
            Name = worksheet.Name, Cells =
                [.. worksheet.Cells.Select(c => new WorkCell(c.Id, c.Name, c.Formula, c.Comments))],
            Variables = new Dictionary<string, string>(worksheet.Variables, StringComparer.OrdinalIgnoreCase)
        };
        ValueBinder.BindRecord(copy, record);
        if (additionalBindings is not null)
            foreach (var binding in additionalBindings)
                ValueBinder.BindValue(copy, binding.Key, binding.Value);
        var values = await _interpreter.EvaluateCellsAsync(copy, token);
        var ordered = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in outputCells)
        {
            if (values.TryGetValue(cell.Name, out var cellVal))
            {
                ordered[cell.Name] = cellVal;
            }
        }

        return ordered;
    }

    private sealed record PendingSortRecord(IntegrationRecord Record, IntegrationDebugRow? RowDebug,
        IntegrationRecord SourceRecord);

    private sealed class SortValueComparer : IComparer<object?>
    {
        public static SortValueComparer Instance { get; } = new();

        public int Compare(object? x, object? y)
        {
            x = NormalizeJsonValue(x);
            y = NormalizeJsonValue(y);
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            if (TryGetNumericValue(x, out var numericX) && TryGetNumericValue(y, out var numericY))
                return numericX.CompareTo(numericY);

            if (x is string textX && y is string textY)
                return StringComparer.OrdinalIgnoreCase.Compare(textX, textY);

            if (x is IComparable comparable && x.GetType().IsInstanceOfType(y))
                return comparable.CompareTo(y);

            return StringComparer.OrdinalIgnoreCase.Compare(
                Convert.ToString(x, CultureInfo.InvariantCulture),
                Convert.ToString(y, CultureInfo.InvariantCulture));
        }

        private static object? NormalizeJsonValue(object? value)
        {
            if (value is not JsonElement json) return value;
            return json.ValueKind switch
            {
                JsonValueKind.String => json.GetString(),
                JsonValueKind.Number when json.TryGetDecimal(out var number) => number,
                JsonValueKind.Number => json.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => json.ToString()
            };
        }

        private static bool TryGetNumericValue(object? value, out decimal numeric)
        {
            var text = value switch
            {
                string stringValue => stringValue,
                IConvertible convertible when value is not bool =>
                    Convert.ToString(convertible, CultureInfo.InvariantCulture),
                _ => null
            };
            return decimal.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out numeric);
        }
    }
}