using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

public sealed class MapResolutionCounters
{
    private readonly Dictionary<string, int> _unresolvedZoneIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _unresolvedLocationIds = new(StringComparer.OrdinalIgnoreCase);

    public int Resolved { get; private set; }
    public int Unresolved { get; private set; }
    public int ResolvedByLocationId { get; private set; }
    public int ResolvedByZoneId { get; private set; }
    public int ResolvedByAlias { get; private set; }
    public int ResolvedByTarget { get; private set; }

    public void Observe(QuestIndexObjectiveLeafDto leaf)
    {
        var map = leaf.Map;
        if (map is null || map.Source is MapSource.Unresolved or MapSource.CatalogUnavailable)
        {
            Unresolved++;

            if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
            {
                var zoneId = leaf.ZoneId.Trim();
                _unresolvedZoneIds[zoneId] = _unresolvedZoneIds.TryGetValue(zoneId, out var current)
                    ? current + 1
                    : 1;
            }

            if (!string.IsNullOrWhiteSpace(leaf.LocationId))
            {
                var locationId = leaf.LocationId.Trim();
                _unresolvedLocationIds[locationId] = _unresolvedLocationIds.TryGetValue(locationId, out var current)
                    ? current + 1
                    : 1;
            }

            return;
        }

        Resolved++;

        switch (map.Source)
        {
            case MapSource.LocationId:
                ResolvedByLocationId++;
                break;
            case MapSource.ZoneId:
                ResolvedByZoneId++;
                break;
            case MapSource.Alias:
                ResolvedByAlias++;
                break;
            case MapSource.Target:
                ResolvedByTarget++;
                break;
        }
    }

    public MapResolutionStatsDto ToDto()
    {
        static IReadOnlyList<KeyValuePair<string, int>> Top(Dictionary<string, int> source)
        {
            return source
                .OrderByDescending(x => x.Value)
                .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                .Take(10)
                .ToList();
        }

        return new MapResolutionStatsDto(
            ResolvedLeafCount: Resolved,
            UnresolvedLeafCount: Unresolved,
            ResolvedByLocationIdCount: ResolvedByLocationId,
            ResolvedByZoneIdCount: ResolvedByZoneId,
            ResolvedByAliasCount: ResolvedByAlias,
            ResolvedByTargetCount: ResolvedByTarget,
            TopUnresolvedZoneIds: Top(_unresolvedZoneIds),
            TopUnresolvedLocationIds: Top(_unresolvedLocationIds));
    }
}
