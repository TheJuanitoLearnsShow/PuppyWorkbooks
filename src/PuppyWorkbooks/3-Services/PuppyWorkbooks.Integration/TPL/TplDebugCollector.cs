using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.TPL;

/// <summary>
///     Collects per-row debug information while records flow through TPL blocks. Each record is associated with the
///     <see cref="IntegrationDebugRow" /> of the source row it came from; steps append their debug entries to that row
///     and completed rows are returned by <see cref="Rows" /> in completion order.
/// </summary>
public sealed class TplDebugCollector
{
    private readonly object _sync = new();
    private readonly ConditionalWeakTable<IntegrationRecord, IntegrationDebugRow> _rowsByRecord = new();
    private readonly HashSet<IntegrationDebugRow> _completed = new(ReferenceEqualityComparer.Instance);
    private readonly List<IntegrationDebugRow> _rows = [];

    public List<IntegrationDebugRow> Rows
    {
        get
        {
            lock (_sync)
            {
                return [.. _rows];
            }
        }
    }

    /// <summary>Starts a new debug row whose input row is a copy of the supplied record's values.</summary>
    public IntegrationDebugRow StartRow(IntegrationRecord record, bool captureInputRow = true)
    {
        ArgumentNullException.ThrowIfNull(record);
        var row = new IntegrationDebugRow
        {
            InputRow = captureInputRow
                ? new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
        lock (_sync)
        {
            _rowsByRecord.AddOrUpdate(record, row);
        }

        return row;
    }

    /// <summary>Appends a step debug entry to the row associated with the record, starting a row if needed.</summary>
    public void AddStep(IntegrationRecord record, IntegrationStepDebug? step)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (step is null) return;
        lock (_sync)
        {
            GetOrStartRow(record).Steps.Add(step);
        }
    }

    /// <summary>
    ///     Associates records produced from <paramref name="source" /> with its debug row. The first produced record
    ///     shares the row, and each additional record receives a copy, as the legacy runner does for fan-out steps.
    ///     Records that already have a row keep it. When nothing is produced, the source row is completed.
    /// </summary>
    public void Propagate(IntegrationRecord source, IReadOnlyCollection<IntegrationRecord> produced)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(produced);
        lock (_sync)
        {
            var row = GetOrStartRow(source);
            if (produced.Count == 0)
            {
                CompleteRow(row);
                return;
            }

            var first = true;
            foreach (var record in produced)
            {
                if (_rowsByRecord.TryGetValue(record, out _))
                {
                    first = false;
                    continue;
                }

                _rowsByRecord.AddOrUpdate(record, first ? row : Clone(row));
                first = false;
            }
        }
    }

    /// <summary>Associates <paramref name="target" /> with the same debug row as <paramref name="source" />.</summary>
    public void Transfer(IntegrationRecord source, IntegrationRecord target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        lock (_sync)
        {
            _rowsByRecord.AddOrUpdate(target, GetOrStartRow(source));
        }
    }

    /// <summary>Marks the row associated with the record as finished; repeated calls are ignored.</summary>
    public void Complete(IntegrationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        lock (_sync)
        {
            CompleteRow(GetOrStartRow(record));
        }
    }

    private IntegrationDebugRow GetOrStartRow(IntegrationRecord record)
    {
        if (_rowsByRecord.TryGetValue(record, out var row)) return row;
        row = new IntegrationDebugRow
        {
            InputRow = new Dictionary<string, object?>(record.Values, StringComparer.OrdinalIgnoreCase)
        };
        _rowsByRecord.AddOrUpdate(record, row);
        return row;
    }

    private void CompleteRow(IntegrationDebugRow row)
    {
        if (_completed.Add(row)) _rows.Add(row);
    }

    private static IntegrationDebugRow Clone(IntegrationDebugRow row)
    {
        return new IntegrationDebugRow
        {
            InputRow = new Dictionary<string, object?>(row.InputRow, StringComparer.OrdinalIgnoreCase),
            Steps = [.. row.Steps]
        };
    }
}