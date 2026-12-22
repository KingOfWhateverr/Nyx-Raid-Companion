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
