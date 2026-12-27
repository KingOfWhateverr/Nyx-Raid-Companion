using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class WatchlistTests
{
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
            Assert.Empty(store.GetPinnedAchievementIds("a"));
            Assert.Null(store.GetPinnedEndingId("a"));
            Assert.Equal(["old"], store.GetPinnedTaskIds("a"));
            var saved = store.SetAllPins("a", ["task"], ["10:2"], ["craft"], [" tpl ", "TPL", "", "other"]);
            Assert.Equal(["tpl", "other"], saved.PinnedItemTpls);
            var savedAchievements = store.SetPinnedAchievementIds("a", [" ach-1 ", "ACH-1", "", "ach-2"]);
            Assert.Equal(["ach-1", "ach-2"], savedAchievements);
            var savedEnding = store.SetPinnedEndingId("a", " 68a6e8f1a7455e5e23099ad8 ");
            Assert.Equal("68a6e8f1a7455e5e23099ad8", savedEnding);
            var savedCraftUnlocks = store.UpdateProfilePinsComplete(
                "a",
                updateTasks: false,
                taskIds: null,
                updateHideout: false,
                hideoutTargets: null,
                updateCrafts: false,
                craftIds: null,
                updateCraftUnlocks: true,
                craftUnlockIds: [" craft-unlock-1 ", "CRAFT-UNLOCK-1", "", "craft-unlock-2"]);
            Assert.Equal(["craft-unlock-1", "craft-unlock-2"], savedCraftUnlocks.PinnedCraftUnlockIds);
            store.SetAllPins("a", ["updated"], ["10:2"], ["craft"]);
            store.SetPinnedItemTpls("b", Enumerable.Range(0, 501).Select(i => $"item-{i}"));
            store.SetPinnedAchievementIds("b", Enumerable.Range(0, 501).Select(i => $"ach-{i}"));

            var reloaded = new PinnedTasksStore(logger, path);
            Assert.Equal(["updated"], reloaded.GetPinnedTaskIds("a"));
            Assert.Equal(["10:2"], reloaded.GetPinnedHideoutTargets("a"));
            Assert.Equal(["craft"], reloaded.GetPinnedCraftIds("a"));
            Assert.Equal(["craft-unlock-1", "craft-unlock-2"], reloaded.GetFullPinsSnapshotComplete("a").CraftUnlockIds);
            Assert.Equal(["tpl", "other"], reloaded.GetPinnedItemTpls("a"));
            Assert.Equal(["ach-1", "ach-2"], reloaded.GetPinnedAchievementIds("a"));
            Assert.Equal("68a6e8f1a7455e5e23099ad8", reloaded.GetPinnedEndingId("a"));
            Assert.Equal(500, reloaded.GetPinnedItemTpls("b").Count);
            Assert.Equal(500, reloaded.GetPinnedAchievementIds("b").Count);
            var revision = reloaded.GetProfileRevision("a");
            reloaded.SetPinnedItemTpls("a", []);
            Assert.NotEqual(revision, reloaded.GetProfileRevision("a"));
            var revisionAfterItems = reloaded.GetProfileRevision("a");
            reloaded.SetPinnedAchievementIds("a", []);
            Assert.NotEqual(revisionAfterItems, reloaded.GetProfileRevision("a"));
            var revisionAfterAchievements = reloaded.GetProfileRevision("a");
            reloaded.SetPinnedEndingId("a", null);
            Assert.NotEqual(revisionAfterAchievements, reloaded.GetProfileRevision("a"));
            var revisionAfterEnding = reloaded.GetProfileRevision("a");
            reloaded.UpdateProfilePinsComplete(
                "a",
                updateTasks: false,
                taskIds: null,
                updateHideout: false,
                hideoutTargets: null,
                updateCrafts: false,
                craftIds: null,
                updateCraftUnlocks: true,
                craftUnlockIds: []);
            Assert.NotEqual(revisionAfterEnding, reloaded.GetProfileRevision("a"));
            Assert.Empty(new PinnedTasksStore(logger, path).GetPinnedItemTpls("a"));
            Assert.Empty(new PinnedTasksStore(logger, path).GetPinnedAchievementIds("a"));
            Assert.Empty(new PinnedTasksStore(logger, path).GetFullPinsSnapshotComplete("a").CraftUnlockIds);
            Assert.Null(new PinnedTasksStore(logger, path).GetPinnedEndingId("a"));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
