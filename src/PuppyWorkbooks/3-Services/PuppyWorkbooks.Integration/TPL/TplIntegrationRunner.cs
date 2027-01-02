using System.Threading.Tasks.Dataflow;
using PuppyWorkbooks.Integration.Engine;
using PuppyWorkbooks.Integration.Engine.WorksheetSteps;
using PuppyWorkbooks.Integration.Models;
using PuppyWorkbooks.Integration.Models.Input;
using PuppyWorkbooks.Integration.Models.Output;
using PuppyWorkbooks.Integration.Providers;
using PuppyWorkbooks.Integration.TPL.ExternalData;
using PuppyWorkbooks.Integration.TPL.Worksheet;

namespace PuppyWorkbooks.Integration.TPL;

/// <summary>Executes integration definitions as an ordered TPL Dataflow pipeline.</summary>
public sealed class TplIntegrationRunner
{
    private readonly IntegrationRunnerOptions _options;
    private readonly int _boundedCapacity;
    private readonly int _maxDegreeOfParallelism;
    private readonly ValueBinder _valueBinder = new();
    private readonly Dictionary<string, CachedOutput> _outputs = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IAsyncDisposable> _inputsToDispose = [];
    private SecretManager? _secretManager;
    private TplDebugCollector? _debug;
    private long _read;
    private long _written;
    private long _excluded;

    public TplIntegrationRunner(IntegrationRunnerOptions? options = null, int boundedCapacity = 100,
        int maxDegreeOfParallelism = 1)
    {
        if (boundedCapacity != DataflowBlockOptions.Unbounded && boundedCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(boundedCapacity));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDegreeOfParallelism);
        _options = options ?? new IntegrationRunnerOptions();
        _boundedCapacity = boundedCapacity;
        _maxDegreeOfParallelism = maxDegreeOfParallelism;
    }

    public async Task<IntegrationResult> RunAsync(IntegrationDefinition definition,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _read = _written = _excluded = 0;
        _outputs.Clear();
        _inputsToDispose.Clear();
        _debug = _options.Debug ? new TplDebugCollector() : null;
        _secretManager = new SecretManager(definition.SecretManager);
        AssignMemoryProviderData(definition);
        AssignActionToMemoryProviders(definition);

        var source = new BufferBlock<IntegrationRecord>(CreateBlockOptions(cancellationToken));
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> current = source;
        try
        {
            for (var index = 0; index < definition.Steps.Count; index++)
            {
                var step = definition.Steps[index];
                cancellationToken.ThrowIfCancellationRequested();
                if (index == 0 && step is InputStep firstInput)
                {
                    var inputBlock = CreateFirstInputBlock(firstInput, cancellationToken);
                    current.LinkTo(inputBlock, new DataflowLinkOptions { PropagateCompletion = true });
                    current = inputBlock;
                }
                else
                {
                    var stepBlock = CreateStepBlock(step, definition, cancellationToken);
                    current.LinkTo(stepBlock, new DataflowLinkOptions { PropagateCompletion = true });
                    current = stepBlock;
                }

                if (index == 0)
                {
                    var countRead = new TransformBlock<IntegrationRecord, IntegrationRecord>(record =>
                    {
                        Interlocked.Increment(ref _read);
                        if (_debug is not null && step is InputStep)
                        {
                            _debug.StartRow(record);
                            _debug.AddStep(record, CreateStepDebug(step, "IOInput", record));
                        }

                        return record;
                    }, CreateBlockOptions(cancellationToken));
                    current.LinkTo(countRead, new DataflowLinkOptions { PropagateCompletion = true });
                    current = countRead;
                }
            }

            var finalRecords = new List<IntegrationRecord>();
            var sink = new ActionBlock<IntegrationRecord>(record =>
            {
                finalRecords.Add(record);
                _debug?.Complete(record);
            }, CreateBlockOptions(cancellationToken));
            current.LinkTo(sink, new DataflowLinkOptions { PropagateCompletion = true });
            var initialRecord =
                new IntegrationRecord(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase));
            if (definition.Steps.Count == 0 || definition.Steps[0] is not InputStep) _debug?.StartRow(initialRecord);
            if (!await source.SendAsync(initialRecord, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("The TPL pipeline rejected its initial record.");
            source.Complete();
            await sink.Completion.ConfigureAwait(false);
            await DisposeOutputsAsync().ConfigureAwait(false);
            foreach (var input in _inputsToDispose) await input.DisposeAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            return new IntegrationResult(_read, _written, _excluded,
                definition.Steps.Any(step => step is ReduceStep) ? finalRecords.LastOrDefault() : null)
            {
                DebugData = _debug?.Rows
            };
        }
        catch (Exception exception)
        {
            ((IDataflowBlock)source).Fault(new InvalidOperationException("The TPL integration pipeline failed."));
            await DisposeOutputsAfterFailureAsync().ConfigureAwait(false);
            foreach (var input in _inputsToDispose)
                try
                {
                    await input.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                }

            if (exception is AggregateException aggregate && aggregate.Flatten().InnerExceptions.Count == 1)
                throw aggregate.Flatten().InnerExceptions[0];
            throw;
        }
    }

    private IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateFirstInputBlock(InputStep step,
        CancellationToken cancellationToken)
    {
        var bound = BindInputStep(step, null);
        if (ShouldUseMock(bound)) return CreateMockInputBlock(bound, cancellationToken);
        return CreateInputBlock(bound, cancellationToken);
    }

    private TransformManyBlock<IntegrationRecord, IntegrationRecord> CreateInputBlock(InputStep step,
        CancellationToken cancellationToken)
    {
        switch (step)
        {
            case CsvInputProviderOptions csv:
                if (csv.Separator != ',' || !csv.HasHeaderRecord)
                    throw new NotSupportedException("TPL CSV input supports comma-separated files with headers.");
                return new CSVInputDataProvider(() => new StreamReader(RequirePath(csv.FilePath, csv)))
                    .CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
            case JsonInputProviderOptions json:
            {
                var provider = JsonInputDataProvider.FromFile(RequirePath(json.FilePath, json), json.JsonPath);
                _inputsToDispose.Add(provider);
                return provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
            }
            case XmlInputProviderOptions xml:
            {
                var provider = new XmlInputDataProvider(RequirePath(xml.FilePath, xml), xml.XmlItemElement);
                _inputsToDispose.Add(provider);
                return provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
            }
            case FileSystemInputProviderOptions fs:
            {
                var provider = new FileSystemInputDataProvider(RequirePath(fs.FilePath, fs), fs.AddFileSizeField,
                    fs.AddCreatedOnDate, fs.AddLastModifiedDateField);
                _inputsToDispose.Add(provider);
                return provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
            }
            case ServiceBusInputProviderOptions serviceBus:
            {
                var provider = new ServiceBusInputDataProvider(serviceBus);
                _inputsToDispose.Add(provider);
                return provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
            }
            default:
                throw new InvalidOperationException($"Unsupported input step type: {step.GetType().Name}");
        }
    }

    private TransformManyBlock<IntegrationRecord, IntegrationRecord> CreateMockInputBlock(InputStep step,
        CancellationToken cancellationToken)
    {
        var source = SelectMockDataSource(step) ?? throw new InvalidOperationException(
            $"Mock data was requested for input step '{step.Id}', but no mock source was defined.");
        var provider = CreateMockInputAdapter(step, source);
        _inputsToDispose.Add(provider);
        return provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken);
    }

    private IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreateStepBlock(IntegrationStep step,
        IntegrationDefinition definition, CancellationToken cancellationToken)
    {
        switch (step)
        {
            case InputStep input:
                return CreatePerRecordBlock(async record =>
                {
                    var bound = BindInputStep(input, record);
                    await using var provider = CreateExternalAdapter(bound);
                    var rows = await ExecuteProviderAsync(provider, record, cancellationToken).ConfigureAwait(false);
                    var merged = MergeMany(record, rows).ToList();
                    if (_debug is not null)
                    {
                        _debug.Propagate(record, merged);
                        foreach (var mergedRecord in merged)
                            _debug.AddStep(mergedRecord, CreateStepDebug(input, "IOInput", mergedRecord));
                    }

                    return merged;
                }, cancellationToken);
            case MapStep map:
                return CreatePerRecordBlock(async record =>
                {
                    var rows = await ExecuteBlockAsync(new MapStepProcessor(map, _debug).CreateBlock(_boundedCapacity,
                        _maxDegreeOfParallelism, cancellationToken), record, cancellationToken).ConfigureAwait(false);
                    return [record];
                    // return MergeMany(record, rows);
                }, cancellationToken);
            case FilterStep filter:
                return CreatePerRecordBlock(async record =>
                {
                    var rows = await ExecuteBlockAsync(new FilterStepProcessor(filter, _debug).CreateBlock(
                        _boundedCapacity,
                        _maxDegreeOfParallelism, cancellationToken), record, cancellationToken).ConfigureAwait(false);
                    if (rows.Count == 0) Interlocked.Increment(ref _excluded);
                    return rows;
                }, cancellationToken);
            case ReduceStep reduce:
                return new ReduceStepProcessor(reduce, _debug).CreateBlock(_boundedCapacity, _maxDegreeOfParallelism,
                    cancellationToken);
            case SortStep sort:
                if (string.IsNullOrWhiteSpace(sort.Field))
                    throw new InvalidOperationException($"Sort step '{sort.Id}' requires a field name.");
                return new SortStepProcessor(sort, _debug).CreateBlock(_boundedCapacity, _maxDegreeOfParallelism,
                    cancellationToken);
            case OutputStep output:
                return CreatePerRecordBlock(record => WriteOutputAsync(output, record, cancellationToken),
                    cancellationToken);
            case ExternalProviderStep provider:
                return CreatePerRecordBlock(async record =>
                {
                    _debug?.AddStep(record, CreateStepDebug(provider, record));
                    return await ProcessExternalStepAsync(provider, record, cancellationToken).ConfigureAwait(false);
                }, cancellationToken);
            case SwitchStep @switch:
            {
                var reduceStates = new Dictionary<ReduceStep, Dictionary<string, object?>>();
                return CreatePerRecordBlock(async record =>
                {
                    var (records, switchDebug) = await ProcessSwitchAsync(@switch, record, reduceStates,
                        cancellationToken).ConfigureAwait(false);
                    _debug?.AddStep(record, switchDebug);
                    return records;
                }, cancellationToken);
            }
            case RunIntegrationStep child:
                return CreatePerRecordBlock(record => RunChildIntegrationAsync(child, record, definition,
                    cancellationToken), cancellationToken);
            default:
                throw new InvalidOperationException($"Unsupported integration step type: {step.GetType().Name}");
        }
    }

    private async Task<IEnumerable<IntegrationRecord>> ProcessExternalStepAsync(ExternalProviderStep step,
        IntegrationRecord record, CancellationToken cancellationToken)
    {
        var bound = BindExternalProviderStep(step, record);
        var isOutput = IsExternalOutput(bound);
        await using var provider = CreateExternalAdapter(bound, isOutput);
        var rows = await ExecuteProviderAsync(provider, record, cancellationToken).ConfigureAwait(false);
        var result = new List<IntegrationRecord>();
        foreach (var row in rows)
        {
            var merged = MergeRecords(record, row);
            var status = provider.LastOutputStatus;
            if (isOutput && status is not null)
            {
                merged[step.Id + ".Status"] = status.Succeeded;
                merged[step.Id + ".StatusMessage"] = status.Message;
                merged[step.Id + ".AffectedRows"] = status.AffectedRows;
                Interlocked.Add(ref _written, status.AffectedRows);
            }

            result.Add(merged);
        }

        return result;
    }

    private async Task<IEnumerable<IntegrationRecord>> WriteOutputAsync(OutputStep step, IntegrationRecord record,
        CancellationToken cancellationToken)
    {
        _debug?.AddStep(record, CreateStepDebug(step, "IOOutput", record));
        var bound = BindOutputStep(step, record);
        var mocked = ShouldUseMock(bound);
        var key = mocked ? $"mock:{bound.Id}" : OutputCacheKey(bound);
        if (!_outputs.TryGetValue(key, out var output))
        {
            output = CreateOutput(bound, mocked, cancellationToken);
            _outputs.Add(key, output);
        }

        if (!await output.Block.SendAsync(record, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException($"Output step '{step.Id}' rejected a record.");
        if (!await output.Block.OutputAvailableAsync(cancellationToken).ConfigureAwait(false)) return [];

        var result = output.Block.Receive<IntegrationRecord>();
        var status = output.LastOutputStatus();
        if (status is not null)
        {
            result[step.Id + ".Status"] = status.Succeeded;
            result[step.Id + ".StatusMessage"] = status.Message;
            result[step.Id + ".AffectedRows"] = status.AffectedRows;
            Interlocked.Add(ref _written, status.AffectedRows);
        }
        else if (output.IsCsv)
        {
            result[step.Id + ".Status"] = true;
            result[step.Id + ".StatusMessage"] = $"Record written to {((CsvOutputProviderOptions)bound).FilePath}";
            result[step.Id + ".AffectedRows"] = 1;
            Interlocked.Increment(ref _written);
        }

        return [result];
    }

    private CachedOutput CreateOutput(OutputStep step, bool mocked, CancellationToken cancellationToken)
    {
        if (mocked)
        {
            var provider = new MockOutputDataProvider();
            return new CachedOutput(provider.CreateBlock(_boundedCapacity, 1, cancellationToken), provider,
                () => provider.LastOutputStatus, false);
        }

        switch (step)
        {
            case CsvOutputProviderOptions csv:
            {
                var provider = new CSVOutputDataProvider(RequirePath(csv.FilePath, step));
                return new CachedOutput(provider.CreateBlock(_boundedCapacity, 1, cancellationToken), provider,
                    () => null, true);
            }
            case JsonOutputProviderOptions json:
            {
                var provider = new JsonOutputDataProvider(RequirePath(json.FilePath, step));
                return new CachedOutput(provider.CreateBlock(_boundedCapacity, 1, cancellationToken), provider,
                    () => provider.LastOutputStatus, false);
            }
            case XmlOutputProviderOptions xml:
            {
                var provider = new XmlOutputDataProvider(RequirePath(xml.FilePath, step), xml.XmlRootElement,
                    xml.XmlRecordElement);
                return new CachedOutput(provider.CreateBlock(_boundedCapacity, 1, cancellationToken), provider,
                    () => provider.LastOutputStatus, false);
            }
            default:
                throw new InvalidOperationException($"Unsupported output step type: {step.GetType().Name}");
        }
    }

    private async Task<(List<IntegrationRecord> Records, IntegrationStepDebug? Debug)> ProcessSwitchAsync(
        SwitchStep step, IntegrationRecord record, Dictionary<ReduceStep, Dictionary<string, object?>> reduceStates,
        CancellationToken cancellationToken)
    {
        var isDebug = _debug is not null;
        var values = await _valueBinder.EvaluateCells(step.Worksheet, record, cancellationToken).ConfigureAwait(false);
        var switchDebug = IntegrationDebugger.InitializeSwitchStepDebug(step, isDebug, values);
        var records = new List<IntegrationRecord> { record };
        foreach (var branch in step.Branches)
        {
            if (string.IsNullOrWhiteSpace(branch.WorkCell))
                throw new InvalidOperationException($"Switch '{step.Id}' has a branch without a WorkCell.");
            if (!values.TryGetValue(branch.WorkCell, out var value))
                throw new InvalidOperationException($"Switch '{step.Id}' does not contain cell '{branch.WorkCell}'.");
            var conditionMet = ValueBinder.ToBoolean(value);
            var branchDebug = IntegrationDebugger.IntegrationBranchDebug(isDebug, branch, conditionMet, switchDebug);
            if (!conditionMet) continue;
            foreach (var branchStep in branch.Steps)
            {
                var next = new List<IntegrationRecord>();
                foreach (var branchRecord in records)
                    next.AddRange(await ProcessBranchStepAsync(branchStep, branchRecord, reduceStates, branchDebug,
                        cancellationToken).ConfigureAwait(false));
                records = next;
            }
        }

        return (records, switchDebug);
    }

    private async Task<IEnumerable<IntegrationRecord>> ProcessBranchStepAsync(IntegrationStep step,
        IntegrationRecord record, Dictionary<ReduceStep, Dictionary<string, object?>> reduceStates,
        IntegrationBranchDebug? branchDebug, CancellationToken cancellationToken)
    {
        var isDebug = _debug is not null;
        switch (step)
        {
            case MapStep map:
            {
                var (result, mapDebug) = await new MapStepProcessor(map).ExecuteMapStep(record, isDebug,
                    cancellationToken).ConfigureAwait(false);
                branchDebug?.AddStep(mapDebug);
                return [result];
            }
            case FilterStep filter:
            {
                var (keep, filterDebug) = await new FilterStepProcessor(filter).ExecuteFilterStep(record, isDebug,
                    cancellationToken).ConfigureAwait(false);
                branchDebug?.AddStep(filterDebug);
                if (keep) return [record];
                Interlocked.Increment(ref _excluded);
                return [];
            }
            case ReduceStep reduce:
            {
                if (!reduceStates.TryGetValue(reduce, out var states))
                    reduceStates[reduce] = states = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                var key = string.IsNullOrWhiteSpace(reduce.GroupByField) ||
                          !record.Values.TryGetValue(reduce.GroupByField, out var group)
                    ? string.Empty
                    : ValueBinder.FormatInputValue(group);
                if (!states.TryGetValue(key, out var state))
                    state = reduce.InitialState ?? ValueBinder.ParseInitialState(reduce.InitialStateJson);
                var (resultRecord, next, reduceDebug) = await new ReduceStepRunner().ExecuteReduceStep(reduce, record,
                    state, isDebug, cancellationToken).ConfigureAwait(false);
                states[key] = next;
                branchDebug?.AddStep(reduceDebug);
                return [resultRecord];
            }
            case SwitchStep nested:
            {
                var (records, nestedDebug) = await ProcessSwitchAsync(nested, record, reduceStates, cancellationToken)
                    .ConfigureAwait(false);
                branchDebug?.AddStep(nestedDebug);
                return records;
            }
            case ExternalProviderStep external:
            {
                var records = (await ProcessExternalStepAsync(external, record, cancellationToken)
                    .ConfigureAwait(false)).ToList();
                if (branchDebug is not null)
                    foreach (var providerRecord in records)
                        branchDebug.AddStep(CreateStepDebug(external, providerRecord));
                return records;
            }
            case InputStep or OutputStep:
                throw new InvalidOperationException(
                    "File input and output steps are not valid inside a switch branch.");
            default:
                throw new InvalidOperationException($"Unsupported switch branch step type: {step.GetType().Name}");
        }
    }

    private async Task<IEnumerable<IntegrationRecord>> RunChildIntegrationAsync(RunIntegrationStep step,
        IntegrationRecord record, IntegrationDefinition parent, CancellationToken cancellationToken)
    {
        var path = Path.IsPathRooted(step.FilePath)
            ? step.FilePath
            : Path.Combine(parent.SourceDirectory ?? Directory.GetCurrentDirectory(), step.FilePath);
        var xml = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        var childDefinition = new IntegrationXmlSerializer().Deserialize(xml,
            Path.GetDirectoryName(Path.GetFullPath(path)));
        object? input = record.Values;
        if (!string.IsNullOrWhiteSpace(step.FromField))
            input = record.Values.TryGetValue(step.FromField, out var field) ? field : null;
        var childOptions = new IntegrationRunnerOptions
        {
            ConnectionFactory = _options.ConnectionFactory,
            HttpClientFactory = _options.HttpClientFactory,
            Debug = _options.Debug,
            UseMockDataForSteps = _options.UseMockDataForSteps,
            Scenario = _options.Scenario,
            InputData = input,
            Action = _options.Action
        };
        var child = await new TplIntegrationRunner(childOptions, _boundedCapacity, _maxDegreeOfParallelism)
            .RunAsync(childDefinition, cancellationToken).ConfigureAwait(false);
        Interlocked.Add(ref _written, child.Written);
        return [record];
    }

    private ExternalDataProvider CreateExternalAdapter(ExternalProviderStep step, bool output = false)
    {
        if (ShouldUseMock(step))
        {
            if (output) return new ProviderAdapter(new MockOutputProvider());
            var source = SelectMockDataSource(step) ?? throw new InvalidOperationException(
                $"No mock data source is configured for step '{step.Id}'.");
            if (step is HttpProviderStep http)
            {
                var jsonProvider = !string.IsNullOrWhiteSpace(source.FilePath)
                    ? new JsonInputProvider(source.FilePath, http.JsonPath)
                    : JsonInputProvider.FromText(GetMockContent(source).Trim(), http.JsonPath);
                return new ProviderAdapter(jsonProvider);
            }

            var csvProvider = !string.IsNullOrWhiteSpace(source.FilePath)
                ? new CsvInputProvider(source.FilePath)
                : CsvInputProvider.FromText(GetMockContent(source).Trim());
            return new ProviderAdapter(csvProvider);
        }

        return step switch
        {
            SqlProviderStep sql when _options.ConnectionFactory is not null => new SqlDataProvider(
                _options.ConnectionFactory(sql.ConnectionString), sql.TableName, sql.Query, sql.CommandType,
                sql.SqlParams),
            HttpProviderStep http when http.ResolvedHttpConfiguration is not null => new HttpDataProvider(
                http.ResolvedHttpConfiguration, http.Endpoint, http.HttpMethod, http.JsonPath, http.PayloadFormat,
                _options.HttpClientFactory),
            MemoryProviderStep memory => new MemoryDataProvider(memory.Data, memory.Action),
            SqlProviderStep => throw new InvalidOperationException("SQL provider requires ConnectionFactory."),
            HttpProviderStep => throw new InvalidOperationException(
                "HTTP provider requires a resolved HTTP configuration."),
            _ => throw new InvalidOperationException("External provider configuration is missing or unsupported.")
        };
    }

    private ExternalDataProvider CreateExternalAdapter(InputStep step)
    {
        if (ShouldUseMock(step))
        {
            var source = SelectMockDataSource(step) ?? throw new InvalidOperationException(
                $"No mock data source is configured for input step '{step.Id}'.");
            return CreateMockInputAdapter(step, source);
        }

        return step switch
        {
            CsvInputProviderOptions csv when csv.Separator == ',' && csv.HasHeaderRecord =>
                new ProviderAdapter(new CsvInputProvider(RequirePath(csv.FilePath, csv))),
            CsvInputProviderOptions => throw new NotSupportedException(
                "TPL CSV input supports comma-separated files with headers."),
            JsonInputProviderOptions json => new JsonInputDataProvider(
                new JsonInputProviderOptions { FilePath = RequirePath(json.FilePath, json), JsonPath = json.JsonPath }),
            XmlInputProviderOptions xml => new XmlInputDataProvider(RequirePath(xml.FilePath, xml), xml.XmlItemElement),
            FileSystemInputProviderOptions fs => new FileSystemInputDataProvider(RequirePath(fs.FilePath, fs),
                fs.AddFileSizeField, fs.AddCreatedOnDate, fs.AddLastModifiedDateField),
            ServiceBusInputProviderOptions serviceBus => new ServiceBusInputDataProvider(serviceBus),
            _ => throw new InvalidOperationException($"Unsupported input step type: {step.GetType().Name}")
        };
    }

    private ExternalDataProvider CreateMockInputAdapter(InputStep step, MockDataSource source)
    {
        return step switch
        {
            JsonInputProviderOptions json => !string.IsNullOrWhiteSpace(source.FilePath)
                ? new JsonInputDataProvider(new JsonInputProviderOptions
                    { FilePath = source.FilePath, JsonPath = json.JsonPath })
                : JsonInputDataProvider.FromText(GetMockContent(source), json.JsonPath),
            XmlInputProviderOptions xml => !string.IsNullOrWhiteSpace(source.FilePath)
                ? new XmlInputDataProvider(source.FilePath, xml.XmlItemElement)
                : XmlInputDataProvider.FromText(GetMockContent(source), xml.XmlItemElement),
            _ => new ProviderAdapter(!string.IsNullOrWhiteSpace(source.FilePath)
                ? new CsvInputProvider(source.FilePath)
                : CsvInputProvider.FromText(GetMockContent(source).Trim()))
        };
    }

    private async Task<List<IntegrationRecord>> ExecuteProviderAsync(ExternalDataProvider provider,
        IntegrationRecord input, CancellationToken cancellationToken)
    {
        return await ExecuteBlockAsync(
            provider.CreateBlock(_boundedCapacity, _maxDegreeOfParallelism, cancellationToken),
            input, cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<IntegrationRecord>> ExecuteBlockAsync(
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> block, IntegrationRecord input,
        CancellationToken cancellationToken)
    {
        if (!await block.SendAsync(input, cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("A TPL processor rejected a record.");
        block.Complete();
        var result = new List<IntegrationRecord>();
        while (await block.OutputAvailableAsync(cancellationToken).ConfigureAwait(false))
            result.Add(block.Receive<IntegrationRecord>());
        await block.Completion.ConfigureAwait(false);
        return result;
    }

    private static IntegrationStepDebug CreateStepDebug(IntegrationStep step, IntegrationRecord record)
    {
        return CreateStepDebug(step, step.GetType().Name.Replace("Step", string.Empty, StringComparison.Ordinal),
            record);
    }

    private static IntegrationStepDebug CreateStepDebug(IntegrationStep step, string stepType,
        IntegrationRecord record)
    {
        return new IntegrationStepDebug
        {
            Id = step.Id,
            StepType = stepType,
            Cells = new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase)
        };
    }

    private IPropagatorBlock<IntegrationRecord, IntegrationRecord> CreatePerRecordBlock(
        Func<IntegrationRecord, Task<IEnumerable<IntegrationRecord>>> action, CancellationToken cancellationToken)
    {
        return new TransformManyBlock<IntegrationRecord, IntegrationRecord>(async record =>
        {
            var produced = (await action(record).ConfigureAwait(false)).ToList();
            _debug?.Propagate(record, produced);
            return produced;
        }, new ExecutionDataflowBlockOptions
        {
            BoundedCapacity = _boundedCapacity,
            CancellationToken = cancellationToken,
            EnsureOrdered = true,
            MaxDegreeOfParallelism = 1
        });
    }

    private ExecutionDataflowBlockOptions CreateBlockOptions(CancellationToken cancellationToken)
    {
        return new ExecutionDataflowBlockOptions
        {
            BoundedCapacity = _boundedCapacity,
            CancellationToken = cancellationToken,
            EnsureOrdered = true,
            MaxDegreeOfParallelism = 1
        };
    }

    private async Task DisposeOutputsAsync()
    {
        foreach (var output in _outputs.Values)
        {
            output.Block.Complete();
            await output.Block.Completion.ConfigureAwait(false);
        }

        foreach (var output in _outputs.Values) await output.Provider.DisposeAsync().ConfigureAwait(false);
        _outputs.Clear();
    }

    private async Task DisposeOutputsAfterFailureAsync()
    {
        foreach (var output in _outputs.Values)
            try
            {
                output.Block.Complete();
                await output.Block.Completion.ConfigureAwait(false);
                await output.Provider.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    await output.Provider.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                }
            }

        _outputs.Clear();
    }


    private OutputStep BindOutputStep(OutputStep step, IntegrationRecord record)
    {
        OutputStep bound = step switch
        {
            CsvOutputProviderOptions csv => new CsvOutputStep
            {
                FilePath = ResolveFieldOrValue(csv.FilePath, csv.FilePathFromField, record),
                FilePathFromField = csv.FilePathFromField
            },
            JsonOutputProviderOptions json => new JsonOutputStep
            {
                FilePath = ResolveFieldOrValue(json.FilePath, json.FilePathFromField, record),
                FilePathFromField = json.FilePathFromField
            },
            XmlOutputProviderOptions xml => new XmlOutputStep
            {
                FilePath = ResolveFieldOrValue(xml.FilePath, xml.FilePathFromField, record),
                FilePathFromField = xml.FilePathFromField,
                XmlRootElement = ResolveFieldOrValue(xml.XmlRootElement, xml.XmlRootElementFromField, record),
                XmlRootElementFromField = xml.XmlRootElementFromField,
                XmlRecordElement = ResolveFieldOrValue(xml.XmlRecordElement, xml.XmlRecordElementFromField, record),
                XmlRecordElementFromField = xml.XmlRecordElementFromField
            },
            _ => throw new InvalidOperationException($"Unsupported output step type: {step.GetType().Name}")
        };
        bound.Id = step.Id;
        return bound;
    }

    private InputStep BindInputStep(InputStep step, IntegrationRecord? record)
    {
        InputStep bound = step switch
        {
            CsvInputProviderOptions csv => new CsvInputStep
            {
                FilePath = ResolveFieldOrValue(csv.FilePath, csv.FilePathFromField, record),
                FilePathFromField = csv.FilePathFromField,
                Separator = csv.Separator,
                HasHeaderRecord = csv.HasHeaderRecord
            },
            JsonInputProviderOptions json => new JsonInputStep
            {
                FilePath = ResolveFieldOrValue(json.FilePath, json.FilePathFromField, record),
                FilePathFromField = json.FilePathFromField,
                JsonPath = ResolveFieldOrValue(json.JsonPath, json.JsonPathFromField, record),
                JsonPathFromField = json.JsonPathFromField
            },
            XmlInputProviderOptions xml => new XmlInputStep
            {
                FilePath = ResolveFieldOrValue(xml.FilePath, xml.FilePathFromField, record),
                FilePathFromField = xml.FilePathFromField,
                XmlItemElement = ResolveFieldOrValue(xml.XmlItemElement, xml.XmlItemElementFromField, record),
                XmlItemElementFromField = xml.XmlItemElementFromField
            },
            FileSystemInputProviderOptions fs => new FileSystemInputStep
            {
                FilePath = ResolveFieldOrValue(fs.FilePath, fs.FilePathFromField, record),
                FilePathFromField = fs.FilePathFromField,
                AddFileSizeField = fs.AddFileSizeField,
                AddCreatedOnDate = fs.AddCreatedOnDate,
                AddLastModifiedDateField = fs.AddLastModifiedDateField
            },
            ServiceBusInputProviderOptions serviceBus => new ServiceBusInputStep
            {
                ConnectionString = ResolveFieldOrValue(serviceBus.ConnectionString,
                    serviceBus.ConnectionStringFromField, record),
                ConnectionStringFromField = serviceBus.ConnectionStringFromField,
                TopicName = ResolveFieldOrValue(serviceBus.TopicName, serviceBus.TopicNameFromField, record),
                TopicNameFromField = serviceBus.TopicNameFromField,
                SubscriptionName = ResolveFieldOrValue(serviceBus.SubscriptionName,
                    serviceBus.SubscriptionNameFromField, record),
                SubscriptionNameFromField = serviceBus.SubscriptionNameFromField
            },
            _ => throw new InvalidOperationException($"Unsupported input step type: {step.GetType().Name}")
        };
        bound.Id = step.Id;
        bound.MockCsvFilePath = ResolveValue(step.MockCsvFilePath, record);
        bound.MockCsv = ResolveValue(step.MockCsv, record);
        bound.MockData = ResolveValue(step.MockData, record);
        foreach (var pair in step.MockDataSources)
            bound.MockDataSources[pair.Key] = new MockDataSource
            {
                Name = pair.Value.Name,
                FilePath = ResolveValue(pair.Value.FilePath, record),
                Content = ResolveValue(pair.Value.Content, record)
            };
        return bound;
    }

    private ExternalProviderStep BindExternalProviderStep(ExternalProviderStep step, IntegrationRecord record)
    {
        ExternalProviderStep bound = step switch
        {
            SqlProviderStep sql => new SqlProviderStep
            {
                ConnectionString = ResolveFieldOrValue(sql.ConnectionString, sql.ConnectionStringFromField, record),
                ConnectionStringFromField = sql.ConnectionStringFromField,
                TableName = ResolveFieldOrValue(sql.TableName, sql.TableNameFromField, record),
                TableNameFromField = sql.TableNameFromField,
                Query = ResolveFieldOrValue(sql.Query, sql.QueryFromField, record),
                QueryFromField = sql.QueryFromField,
                CommandType = sql.CommandType,
                SqlParams = sql.SqlParams
            },
            HttpProviderStep http => new HttpProviderStep
            {
                HttpConfiguration = http.HttpConfiguration,
                Endpoint = ResolveFieldOrValue(http.Endpoint, http.EndpointFromField, record),
                EndpointFromField = http.EndpointFromField,
                HttpMethod = ResolveValue(string.IsNullOrWhiteSpace(http.HttpMethod) ? "GET" : http.HttpMethod, record),
                JsonPath = ResolveFieldOrValue(http.JsonPath, http.JsonPathFromField, record),
                JsonPathFromField = http.JsonPathFromField,
                PayloadFormat = http.PayloadFormat,
                ResolvedHttpConfiguration = BindHttpConfiguration(http.ResolvedHttpConfiguration, record)
            },
            MemoryProviderStep memory => new MemoryProviderStep { Data = memory.Data, Action = memory.Action },
            _ => throw new InvalidOperationException($"Unsupported external provider step type: {step.GetType().Name}")
        };
        bound.Id = step.Id;
        bound.MockCsvFilePath = ResolveValue(step.MockCsvFilePath, record);
        bound.MockCsv = ResolveValue(step.MockCsv, record);
        bound.MockData = ResolveValue(step.MockData, record);
        foreach (var pair in step.MockDataSources)
            bound.MockDataSources[pair.Key] = new MockDataSource
            {
                Name = pair.Value.Name,
                FilePath = ResolveValue(pair.Value.FilePath, record),
                Content = ResolveValue(pair.Value.Content, record)
            };
        return bound;
    }

    private HttpProviderSettings? BindHttpConfiguration(HttpProviderSettings? settings, IntegrationRecord record)
    {
        return settings is null
            ? null
            : new HttpProviderSettings
            {
                Name = settings.Name,
                BaseUrl = ResolveFieldOrValue(settings.BaseUrl, settings.BaseUrlFromField, record),
                BaseUrlFromField = settings.BaseUrlFromField,
                HttpClientName = ResolveValue(settings.HttpClientName, record),
                OAuthClientId = ResolveFieldOrValue(settings.OAuthClientId, settings.OAuthClientIdFromField, record),
                OAuthClientIdFromField = settings.OAuthClientIdFromField,
                OAuthClientSecret = ResolveFieldOrValue(settings.OAuthClientSecret, settings.OAuthClientSecretFromField,
                    record),
                OAuthClientSecretFromField = settings.OAuthClientSecretFromField,
                OAuthScope = ResolveFieldOrValue(settings.OAuthScope, settings.OAuthScopeFromField, record),
                OAuthScopeFromField = settings.OAuthScopeFromField
            };
    }

    private bool ShouldUseMock(IntegrationStep step)
    {
        var setting = _options.UseMockDataForSteps?.Trim();
        return !string.IsNullOrWhiteSpace(setting) && (setting.Equals("ALL", StringComparison.OrdinalIgnoreCase) ||
                                                       setting.Split(',',
                                                               StringSplitOptions.RemoveEmptyEntries |
                                                               StringSplitOptions.TrimEntries)
                                                           .Any(id => id.Equals(step.Id,
                                                               StringComparison.OrdinalIgnoreCase)));
    }

    private MockDataSource? SelectMockDataSource(InputStep step)
    {
        if (step.MockDataSources.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(_options.Scenario) &&
                step.MockDataSources.TryGetValue(_options.Scenario, out var selected)) return selected;
            return step.MockDataSources.Values.FirstOrDefault();
        }

        if (!string.IsNullOrWhiteSpace(step.MockCsvFilePath))
            return new MockDataSource { FilePath = step.MockCsvFilePath };
        var content = !string.IsNullOrWhiteSpace(step.MockCsv) ? step.MockCsv : step.MockData;
        return string.IsNullOrWhiteSpace(content) ? null : new MockDataSource { Content = content };
    }

    private MockDataSource? SelectMockDataSource(ExternalProviderStep step)
    {
        if (step.MockDataSources.Count > 0)
        {
            if (!string.IsNullOrWhiteSpace(_options.Scenario) &&
                step.MockDataSources.TryGetValue(_options.Scenario, out var selected)) return selected;
            return step.MockDataSources.Values.FirstOrDefault();
        }

        if (!string.IsNullOrWhiteSpace(step.MockCsvFilePath))
            return new MockDataSource { FilePath = step.MockCsvFilePath };
        var content = !string.IsNullOrWhiteSpace(step.MockCsv) ? step.MockCsv : step.MockData;
        return string.IsNullOrWhiteSpace(content) ? null : new MockDataSource { Content = content };
    }

    private bool IsExternalOutput(ExternalProviderStep step)
    {
        return step switch
        {
            SqlProviderStep sql => !string.IsNullOrWhiteSpace(sql.TableName) ||
                                   sql.Query.TrimStart().StartsWith("INSERT ", StringComparison.OrdinalIgnoreCase) ||
                                   sql.Query.TrimStart().StartsWith("UPDATE ", StringComparison.OrdinalIgnoreCase) ||
                                   sql.Query.TrimStart().StartsWith("DELETE ", StringComparison.OrdinalIgnoreCase) ||
                                   sql.Query.TrimStart().StartsWith("MERGE ", StringComparison.OrdinalIgnoreCase) ||
                                   sql.CommandType == SqlCommandType.StoredProcedure,
            HttpProviderStep http => !string.IsNullOrWhiteSpace(http.HttpMethod) &&
                                     !http.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
                                     !http.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase),
            MemoryProviderStep memory => memory.Data is null || memory.Action is not null,
            _ => false
        };
    }

    private void AssignMemoryProviderData(IntegrationDefinition definition)
    {
        var step = definition.Steps.OfType<MemoryProviderStep>().FirstOrDefault();
        if (_options.InputData is not null && step is not null) step.Data = _options.InputData;
    }

    private void AssignActionToMemoryProviders(IntegrationDefinition definition)
    {
        var action = _options.Action ?? _options.OutputAction;
        if (action is null) return;
        var step = definition.Steps.OfType<MemoryProviderStep>().LastOrDefault();
        if (step is not null && (step.Data is null || definition.Steps.IndexOf(step) > 0)) step.Action ??= action;
    }

    private string ResolveFieldOrValue(string value, string fromField, IntegrationRecord? record)
    {
        return ValueBinder.ResolveFieldOrValue(value, fromField, record, _secretManager);
    }

    private string ResolveValue(string value, IntegrationRecord? record = null)
    {
        return ValueBinder.ResolveValue(value, record, _secretManager);
    }

    private static string RequirePath(string path, IntegrationStep step)
    {
        return !string.IsNullOrWhiteSpace(path)
            ? path
            : throw new InvalidOperationException($"Step '{step.Id}' requires a file path.");
    }

    private static string GetMockContent(MockDataSource source)
    {
        return !string.IsNullOrWhiteSpace(source.Content) ? source.Content : source.RawText;
    }

    private static IntegrationRecord MergeRecords(IntegrationRecord existing, IntegrationRecord later)
    {
        var values = new Dictionary<string, object?>(existing.Values, StringComparer.OrdinalIgnoreCase);
        foreach (var pair in later.Values) values[pair.Key] = pair.Value;
        return new IntegrationRecord(values);
    }

    private static IEnumerable<IntegrationRecord> MergeMany(IntegrationRecord existing,
        IEnumerable<IntegrationRecord> records)
    {
        return records.Select(record => MergeRecords(existing, record));
    }

    private static string OutputCacheKey(OutputStep step)
    {
        return step switch
        {
            CsvOutputProviderOptions csv => $"csv:{csv.Id}:{csv.FilePath}",
            JsonOutputProviderOptions json => $"json:{json.Id}:{json.FilePath}",
            XmlOutputProviderOptions xml => $"xml:{xml.Id}:{xml.FilePath}:{xml.XmlRootElement}:{xml.XmlRecordElement}",
            _ => $"{step.GetType().Name}:{step.Id}"
        };
    }

    private sealed record CachedOutput(
        IPropagatorBlock<IntegrationRecord, IntegrationRecord> Block,
        IAsyncDisposable Provider,
        Func<OutputStatus?> LastOutputStatus,
        bool IsCsv);

    private sealed class ProviderAdapter(IExternalDataStep provider) : ExternalDataProvider(provider);
}