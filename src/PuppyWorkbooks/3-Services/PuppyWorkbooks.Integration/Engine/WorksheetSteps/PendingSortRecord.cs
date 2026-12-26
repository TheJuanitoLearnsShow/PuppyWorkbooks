using PuppyWorkbooks.Integration.Models;

namespace PuppyWorkbooks.Integration.Engine.WorksheetSteps;

public sealed record PendingSortRecord(IntegrationRecord Record, IntegrationDebugRow? RowDebug,
    IntegrationRecord SourceRecord);