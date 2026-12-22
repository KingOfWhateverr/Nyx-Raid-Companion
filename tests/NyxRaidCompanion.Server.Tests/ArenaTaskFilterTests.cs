using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ArenaTaskFilterTests
{
    [Fact]
    public void ArenaFailObjectiveExclusion()
    {
        // TaskContainsArenaObjectives ignores failObjectives that reference Arena when normal objectives do not.
        var nonArenaObjective = new TaskIndexObjectiveDto(
            RootConditionId: "cond-1",
            RootConditionType: "VisitPlace",
            Leaves:
            [
                new TaskIndexObjectiveLeafDto(
                    ObjectiveId: "task-1:cond-1",
                    ConditionId: "cond-1",
                    ConditionGuid: null,
                    MissingConditionGuid: false,
                    ConditionType: "VisitPlace",
                    Depth: 0,
                    Path: "root[0]",
                    Map: new MapRefDto("bigmap", "Customs", MapSource.ZoneId)),
            ]);
        var arenaObjective = new TaskIndexObjectiveDto(
            RootConditionId: "cond-fail-arena",
            RootConditionType: "CounterCreator",
            Leaves:
            [
                new TaskIndexObjectiveLeafDto(
                    ObjectiveId: "task-1:cond-fail-arena",
                    ConditionId: "cond-fail-arena",
                    ConditionGuid: null,
                    MissingConditionGuid: false,
                    ConditionType: "CounterCreator",
                    Depth: 0,
                    Path: "root[0]",
                    Map: new MapRefDto(MapConstants.ArenaId, "Arena", MapSource.ZoneId)),
            ]);

        Assert.False(TaskIndexBuilder.TaskContainsArenaObjectives([nonArenaObjective], [arenaObjective]));
        Assert.True(TaskIndexBuilder.TaskContainsArenaObjectives([arenaObjective], []));
    }
}
