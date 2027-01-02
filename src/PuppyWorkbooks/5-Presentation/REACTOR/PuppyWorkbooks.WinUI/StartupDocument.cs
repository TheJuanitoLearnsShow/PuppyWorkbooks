using PuppyWorkbooks;

internal sealed record StartupDocument(
    WorkSheet Worksheet,
    string? FilePath,
    string? InputDataPath,
    bool TestMode,
    string Scenario,
    string Status);