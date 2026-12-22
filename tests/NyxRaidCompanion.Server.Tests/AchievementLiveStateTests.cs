using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class AchievementLiveStateTests
{
    [Fact]
    public void LiveConditionsAcceptWideAndJsonNumbersAndRejectOverflowingInts()
    {
        var pmc = new
        {
            Variables = new Dictionary<string, object> { ["long"] = 42L, ["double"] = 2.5, ["json"] = System.Text.Json.JsonSerializer.SerializeToElement(9.5) },
            Overflow = (long)int.MaxValue + 1
        };
        var state = new PmcLiveConditionState(new SelectedPmcProfileResult(("id", pmc)), [], new Dictionary<string, TaskStatus>());
        Assert.Equal(42, state.Evaluate("GlobalVariableValue", new("long", 100, ">="))?.Current);
        Assert.Equal(2.5, state.Evaluate("GlobalVariableValue", new("double", 100, ">="))?.Current);
        Assert.Equal(9.5, state.Evaluate("GlobalVariableValue", new("json", 100, ">="))?.Current);
        Assert.Null(ProfileValueReader.TryGetInt(pmc, "Overflow"));
    }

    [Fact]
    public void LiveStateReadsProfileVariablesStashLeagueAndLocations()
    {
        const string group = "6916913beb80878779ec9b2b";
        const string first = "691690f0636d76792f8e7e4f";
        const string second = "69169111475c258cb813c465";
        var templates = CreateTemplates();
        templates.VariableGroups.Add(new() { Id = group, Variables = [first, second] });
        templates.LeagueRanks.Add(new() { Name = "league_rank_test", Picture = "", Rewards = [] });
        var (_, names) = CreateNames(templates, new GlobalLocaleDictionary { ["league_rank_test name"] = "Rookie" });
        var profile = new SelectedPmcProfileResult(("id", new
        {
            Info = new { PrestigeLevel = 4 },
            Variables = new Dictionary<MongoId, int> { [first] = 2, [second] = 3 },
            CompletableItems = new Dictionary<MongoId, bool> { [first] = true, [second] = false },
            Inventory = new { Stash = "stash", Items = new[] { new { Id = "stack", Template = first, ParentId = "stash", Upd = new { StackObjectsCount = 7 } } } },
            LeagueRank = 1,
            LeagueMaxRank = 3,
            UnlockedLocations = new List<string> { "Customs", "bigmap" }
        }));
        var state = new PmcLiveConditionState(profile, [], new Dictionary<string, TaskStatus>(), templates);
        Assert.True(state.Evaluate("PrestigeLevel", new(null, 4, ">="))?.IsComplete);
        Assert.Equal(2, state.Evaluate("GlobalVariableValue", new(first, 10, ">="))?.Current);
        Assert.Equal(5, state.Evaluate("GlobalVariableValue", new(group, 10, ">="))?.Current);
        Assert.True(state.Evaluate("CompletableItem", new(first, 1, ">="))?.IsComplete);
        Assert.False(state.Evaluate("CompletableItem", new(second, 1, ">="))?.IsComplete);
        Assert.Equal(7, state.Evaluate("HasItem", new(first, 10, ">="))?.Current);
        var dto = ProfileTaskStatusSnapshotProvider.ReadProgression(profile, templates, names);
        Assert.Equal(1, dto.LeagueRank);
        Assert.Equal(3, dto.LeagueMaxRank);
        Assert.Equal("Rookie", dto.LeagueRankName);
        Assert.Equal("bigmap", Assert.Single(dto.UnlockedLocations!));

        static string Version(TaskStatusProfileDto profile) => ProfileTaskStatusSnapshotProvider.ComputeStatusVersion(
            TaskStatusVersionKeys.Empty, "id", "", "", 1, [], new Dictionary<string, TaskStatus>(),
            new Dictionary<string, IReadOnlyCollection<string>>(), new Dictionary<string, int>(), "index", profile: profile);

        var version = Version(dto);
        Assert.NotEqual(version, Version(dto with { LeagueRank = 2 }));
        Assert.NotEqual(version, Version(dto with { LeagueMaxRank = 4 }));
        Assert.NotEqual(version, Version(dto with { LeagueRankName = "Recruit" }));
        Assert.NotEqual(version, Version(dto with { UnlockedLocations = ["woods"] }));
    }
}
