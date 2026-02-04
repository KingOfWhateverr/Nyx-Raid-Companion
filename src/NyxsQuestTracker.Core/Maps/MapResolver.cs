using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Map resolution is temporarily disabled.
/// <para>
/// All objectives will be treated as having an unresolved map until the resolver is rebuilt.
/// </para>
/// </summary>
public static class MapResolver
{
    /// <summary>
    /// Always returns <see cref="MapSource.Unresolved"/> with a null id/name.
    /// </summary>
    public static MapRefDto Resolve(
        string? zoneId,
        string? locationId,
        string? target,
        string? objectiveText,
        MapCatalog? catalog)
    {
        return new MapRefDto(Id: null, Name: null, Source: MapSource.Unresolved);
    }
}
