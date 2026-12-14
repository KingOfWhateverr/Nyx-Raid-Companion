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
    public int FailResolved { get; private set; }
    public int FailUnresolved { get; private set; }

    public void Observe(TaskIndexObjectiveLeafDto leaf)
        => Observe(leaf, isFailObjective: false);

    public void ObserveFail(TaskIndexObjectiveLeafDto leaf)
        => Observe(leaf, isFailObjective: true);

    public void Observe(TaskIndexObjectiveLeafDto leaf, bool isFailObjective)
    {
        var map = leaf.Map;
        if (map is null || map.Source is MapSource.Unresolved or MapSource.CatalogUnavailable)
        {
            if (isFailObjective)
            {
                FailUnresolved++;
            }
            else
            {
                Unresolved++;
            }

            return;
        }

        if (isFailObjective)
        {
            FailResolved++;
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

    public void RecordFailCounters(MapResolutionCounters failCounters)
    {
        if (failCounters is null)
        {
            return;
        }

        FailResolved += failCounters.Resolved + failCounters.FailResolved;
        FailUnresolved += failCounters.Unresolved + failCounters.FailUnresolved;
    }

    public void MergeFrom(MapResolutionCounters other)
    {
        if (other is null)
        {
            return;
        }

        Resolved += other.Resolved;
        Unresolved += other.Unresolved;
        ResolvedByLocationId += other.ResolvedByLocationId;
        ResolvedByZoneId += other.ResolvedByZoneId;
        ResolvedByAlias += other.ResolvedByAlias;
        ResolvedByTarget += other.ResolvedByTarget;
        FailResolved += other.FailResolved;
        FailUnresolved += other.FailUnresolved;
    }
}
