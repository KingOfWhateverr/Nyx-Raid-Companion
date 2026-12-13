using NyxRaidCompanion.Server.Status;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptQuestConfigProviderTests
{
    private const string FirstQuestId = "111111111111111111111111";
    private const string SecondQuestId = "222222222222222222222222";
    private const string ThirdQuestId = "333333333333333333333333";

    [Fact]
    public void ProviderProjectsFreshSnapshotsFromInjectedQuestConfig()
    {
        var config = CreateQuestConfig();
        config.UsecOnlyQuests.Add(new MongoId(FirstQuestId));
        var provider = new SptQuestConfigProvider(config);

        var first = provider.GetOrLoad();
        config.UsecOnlyQuests.Clear();
        config.UsecOnlyQuests.Add(new MongoId(SecondQuestId));
        config.BearOnlyQuests.Add(new MongoId(ThirdQuestId));
        var second = provider.GetOrLoad();

        Assert.Contains(FirstQuestId, first.UsecOnlyQuestIds);
        Assert.DoesNotContain(FirstQuestId, second.UsecOnlyQuestIds);
        Assert.Contains(SecondQuestId, second.UsecOnlyQuestIds);
        Assert.Contains(ThirdQuestId, second.BearOnlyQuestIds);
    }

    [Fact]
    public void EventProjectionPreservesInjectedGateCategories()
    {
        var eventQuests = new Dictionary<MongoId, EventQuestData>
        {
            [new MongoId(FirstQuestId)] = CreateEventQuestData(SeasonalEventType.Christmas),
            [new MongoId(SecondQuestId)] = CreateEventQuestData(SeasonalEventType.Halloween),
            [new MongoId(ThirdQuestId)] = CreateEventQuestData(SeasonalEventType.Promo)
        };

        var projected = EventQuestCatalogFileService.ProjectEventQuestGates(eventQuests);

        Assert.Collection(
            projected,
            gate =>
            {
                Assert.Equal(FirstQuestId, gate.QuestId);
                Assert.Equal("christmas", Assert.Single(gate.Categories));
            },
            gate =>
            {
                Assert.Equal(SecondQuestId, gate.QuestId);
                Assert.Equal("halloween", Assert.Single(gate.Categories));
            },
            gate =>
            {
                Assert.Equal(ThirdQuestId, gate.QuestId);
                Assert.Equal("general", Assert.Single(gate.Categories));
            });
    }

    private static EventQuestData CreateEventQuestData(SeasonalEventType season)
        => new()
        {
            Name = season.ToString(),
            Season = season,
            StartTimestamp = 0,
            EndTimestamp = 0,
            Yearly = false
        };

    private static QuestConfig CreateQuestConfig()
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
