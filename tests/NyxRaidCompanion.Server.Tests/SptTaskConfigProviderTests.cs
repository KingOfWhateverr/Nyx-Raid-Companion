using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptTaskConfigProviderTests
{
    private const string FirstTaskId = "111111111111111111111111";
    private const string SecondTaskId = "222222222222222222222222";
    private const string ThirdTaskId = "333333333333333333333333";

    [Fact]
    public void ProviderProjectsFreshSnapshotsFromInjectedTaskConfig()
    {
        var config = CreateTaskConfig();
        config.UsecOnlyQuests.Add(new MongoId(FirstTaskId));
        var provider = new SptTaskConfigProvider(config);

        var first = provider.GetOrLoad();
        config.UsecOnlyQuests.Clear();
        config.UsecOnlyQuests.Add(new MongoId(SecondTaskId));
        config.BearOnlyQuests.Add(new MongoId(ThirdTaskId));
        var second = provider.GetOrLoad();

        Assert.Contains(FirstTaskId, first.UsecOnlyTaskIds);
        Assert.DoesNotContain(FirstTaskId, second.UsecOnlyTaskIds);
        Assert.Contains(SecondTaskId, second.UsecOnlyTaskIds);
        Assert.Contains(ThirdTaskId, second.BearOnlyTaskIds);
    }

    [Fact]
    public void EditionRulesAreCaseInsensitiveAndBlacklistTakesPrecedence()
    {
        var config = CreateTaskConfig();
        config.ProfileWhitelist[new MongoId(FirstTaskId)] = ["edge_of_darkness", "standard"];
        config.ProfileBlacklist["Standard"] = [new MongoId(FirstTaskId), new MongoId(SecondTaskId)];
        var snapshot = new SptTaskConfigProvider(config).GetOrLoad();

        Assert.True(snapshot.AllowsEdition(FirstTaskId, "EDGE_OF_DARKNESS"));
        Assert.False(snapshot.AllowsEdition(FirstTaskId, "standard"));
        Assert.False(snapshot.AllowsEdition(FirstTaskId, "left_behind"));
        Assert.False(snapshot.AllowsEdition(SecondTaskId, "standard"));
        Assert.True(snapshot.AllowsEdition(ThirdTaskId, "standard"));
        Assert.True(snapshot.AllowsEdition(FirstTaskId, edition: null));
        Assert.Equal("usec", TaskIndexBuilder.NormalizeRequiredSide("USEC"));
        Assert.Equal("bear", TaskIndexBuilder.NormalizeRequiredSide("bEaR"));
    }

    [Fact]
    public void EventProjectionPreservesInjectedGateCategories()
    {
        var eventTasks = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(FirstTaskId)] = CreateEventTaskData(SeasonalEventType.Christmas),
            [new MongoId(SecondTaskId)] = CreateEventTaskData(SeasonalEventType.Halloween),
            [new MongoId(ThirdTaskId)] = CreateEventTaskData(SeasonalEventType.Promo)
        };

        var projected = SptTaskConfigProvider.ProjectEventTaskGates(eventTasks);

        Assert.Collection(
            projected,
            gate =>
            {
                Assert.Equal(FirstTaskId, gate.TaskId);
                Assert.Equal("christmas", Assert.Single(gate.Categories));
            },
            gate =>
            {
                Assert.Equal(SecondTaskId, gate.TaskId);
                Assert.Equal("halloween", Assert.Single(gate.Categories));
            },
            gate =>
            {
                Assert.Equal(ThirdTaskId, gate.TaskId);
                Assert.Equal("general", Assert.Single(gate.Categories));
            });
    }

    private static EventQuestData CreateEventTaskData(SeasonalEventType season)
        => new()
        {
            Name = season.ToString(),
            Season = season,
            StartTimestamp = 0,
            EndTimestamp = 0,
            Yearly = false
        };

    private static QuestConfig CreateTaskConfig()
        => new()
        {
            MailRedeemTimeHours = [],
            UsecOnlyQuests = [],
            BearOnlyQuests = [],
            ProfileBlacklist = [],
            ProfileWhitelist = [],
            RepeatableQuestTemplates = null!,
            ShowNonSeasonalEventQuests = false,
            EventQuests = [],
            RepeatableQuests = [],
            LocationIdMap = [],
            HiddenVariableGates = [],
            WithheldQuests = []
        };
}
