using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Coarse resolution state for an objective leaf as shown to clients.
/// This is intentionally small and stable; more detailed provenance is tracked via MapSource/diagnostics.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObjectiveResolutionState
{
    /// <summary>
    /// The objective has not been resolved to a specific map/location.
    /// </summary>
    Unresolved = 0,

    /// <summary>
    /// The objective has been resolved to a specific map/location.
    /// </summary>
    Resolved = 1,

    /// <summary>
    /// The objective was evaluated but cannot be resolved deterministically (e.g. ambiguous signals).
    /// </summary>
    Unknown = 2
}
