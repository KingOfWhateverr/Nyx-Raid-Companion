using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

public sealed class MapResolutionCounters
{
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
}
