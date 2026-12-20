using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class Bc4FeaturesTests
{
    [Fact]
    public void VersionsResponseDefaultsRaidCharacterToNullAndPreservesExplicitValues()
    {
        var versions = new RaidBoardVersionsResponseDto("1", "index", "profile", "status", "items",
            "hideout", "skills", "achievements");

        Assert.Null(versions.InRaidCharacter);
        Assert.Equal("pmc", (versions with { InRaidCharacter = "pmc" }).InRaidCharacter);
        Assert.Equal("scav", (versions with { InRaidCharacter = "scav" }).InRaidCharacter);
    }

    [Fact]
    public void UnlockedLightkeeperNeedsAnExplicitQuestWhilePraporCanOfferRoots()
    {
        const string lightkeeper = "638f541a29ffd1183d187f57";
        const string prapor = "54cb50c76803fa8b248b4571";
        var pmc = new PmcData
        {
            Info = new Info { Nickname = "Fresh", Side = "Usec", Level = 1 },
            Quests = [],
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [new MongoId(lightkeeper)] = new TraderInfo { Unlocked = true },
                [new MongoId(prapor)] = new TraderInfo { Unlocked = true },
            },
        };
        static TaskTreeTraderDto TraderWithRoot(string traderId, string taskId) =>
            new(traderId, traderId, [new TaskBranchDto(taskId, taskId, null, traderId, 1, "Any",
                [], [], [], [], [], "unknown", null, null, [], [], [], [], [], [])]);

        var tree = new TaskTreeIndexResponseDto("1", "roots", "", 0, new(2, 2, 0, 0),
            [TraderWithRoot(lightkeeper, "keeper"), TraderWithRoot(prapor, "starter")]);
        var index = new TaskIndexProvider(new TaskIndexRuntimeState(), null!, null!);
        var provider = new ProfileTaskStatusSnapshotProvider(null!, index, new TaskStatusVersionCache(), new RaidBoardSnapshotCache());
        var prepared = provider.PrepareStatusSnapshot(new SelectedPmcProfileResult(("fresh", pmc)), tree);
        var status = provider.BuildStatusSnapshot(prepared);
        Assert.Contains(status.Traders, trader => trader.TraderId == lightkeeper && trader.Unlocked);
        var tasks = status.Tasks.ToDictionary(task => task.TaskId);
        Assert.Equal(TaskStatus.Locked, tasks["keeper"].Status);
        Assert.Equal(TaskStatus.AvailableForStart, tasks["starter"].Status);
    }

    [Fact]
    public void WatchlistRoundTripsAndSurvivesLegacyPinUpdates()
    {
        var directory = Directory.CreateTempSubdirectory("nrc-watchlist-");
        try
        {
            var path = System.IO.Path.Combine(directory.FullName, "pins.json");
            File.WriteAllText(path, """{"byProfileId":{"a":["old"]}}""");
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var store = new PinnedTasksStore(logger, path);
            Assert.Empty(store.GetPinnedItemTpls("a"));
            Assert.Equal(["old"], store.GetPinnedTaskIds("a"));
            var saved = store.SetAllPins("a", ["task"], ["10:2"], ["craft"], [" tpl ", "TPL", "", "other"]);
            Assert.Equal(["tpl", "other"], saved.PinnedItemTpls);
            store.SetAllPins("a", ["updated"], ["10:2"], ["craft"]);
            store.SetPinnedItemTpls("b", Enumerable.Range(0, 501).Select(i => $"item-{i}"));

            var reloaded = new PinnedTasksStore(logger, path);
            Assert.Equal(["updated"], reloaded.GetPinnedTaskIds("a"));
            Assert.Equal(["10:2"], reloaded.GetPinnedHideoutTargets("a"));
            Assert.Equal(["craft"], reloaded.GetPinnedCraftIds("a"));
            Assert.Equal(["tpl", "other"], reloaded.GetPinnedItemTpls("a"));
            Assert.Equal(500, reloaded.GetPinnedItemTpls("b").Count);
            var revision = reloaded.GetProfileRevision("a");
            reloaded.SetPinnedItemTpls("a", []);
            Assert.NotEqual(revision, reloaded.GetProfileRevision("a"));
            Assert.Empty(new PinnedTasksStore(logger, path).GetPinnedItemTpls("a"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
