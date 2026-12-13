using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

// Keep this intentionally small and stable for clients. More detailed provenance lives in MapSource and diagnostics.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ObjectiveResolutionState
{
    Unresolved = 0,
    Resolved = 1,
    Unknown = 2
}
