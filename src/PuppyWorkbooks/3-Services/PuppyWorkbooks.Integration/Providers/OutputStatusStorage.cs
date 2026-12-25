using System.Runtime.CompilerServices;
using PuppyWorkbooks.Integration.Models.Output;

namespace PuppyWorkbooks.Integration.Providers;

internal static class OutputStatusStorage
{
    private sealed class StatusHolder
    {
        public OutputStatus? Status;
    }

    private static readonly ConditionalWeakTable<IExternalDataStep, StatusHolder> Statuses = new();

    public static OutputStatus? Get(IExternalDataStep provider)
    {
        return Statuses.TryGetValue(provider, out var holder) ? Volatile.Read(ref holder.Status) : null;
    }

    public static void Set(IExternalDataStep provider, OutputStatus status)
    {
        var holder = Statuses.GetValue(provider, static _ => new StatusHolder());
        Volatile.Write(ref holder.Status, status);
    }
}