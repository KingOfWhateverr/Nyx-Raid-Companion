namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Minimal DTO used by the Milestone 0 health endpoint.
/// </summary>
public sealed record HealthDto(string Name, string Version, string Utc);
