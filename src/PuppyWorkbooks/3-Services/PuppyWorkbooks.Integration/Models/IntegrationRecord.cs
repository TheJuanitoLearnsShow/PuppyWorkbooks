namespace PuppyWorkbooks.Integration.Models;

public sealed record IntegrationRecord(Dictionary<string, object?> Values)
{
    public object? this[string key] { get => Values.GetValueOrDefault(key); set => Values[key] = value; }
    
    public string GetValueAsString(string key) => Values.TryGetValue(key, out var value) ? value?.ToString() : string.Empty;
}