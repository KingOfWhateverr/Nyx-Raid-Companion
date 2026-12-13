using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptTraderDatabaseProjectionTests
{
    private const string TraderId = "aaaaaaaaaaaaaaaaaaaaaaaa";
    private const string AssortId = "bbbbbbbbbbbbbbbbbbbbbbbb";
    private const string ItemTpl = "cccccccccccccccccccccccc";
    private const string StartedQuestId = "dddddddddddddddddddddddd";
    private const string SuccessQuestId = "eeeeeeeeeeeeeeeeeeeeeeee";
    private const string CustomizationId = "ffffffffffffffffffffffff";
    private const string SuitQuestId = "111111111111111111111111";
    private const string LaterQuestId = "222222222222222222222222";
    private const string FirstReceivedItemTpl = "333333333333333333333333";
    private const string SecondReceivedItemTpl = "444444444444444444444444";

    [Fact]
    public void ServiceProjectionObservesTypedServicesAddedAfterConstruction()
    {
        var traders = new TradersTable();
        var catalog = new TraderServiceCatalog(traders);
        var index = new TraderQuestServiceUnlockIndex(
            catalog,
            _ => "Test Trader",
            (serviceType, items) => $"{serviceType}:{items.Count}");

        var trader = CreateTrader();
        trader.Services =
        [
            new TraderServiceModel
            {
                ServiceType = TraderServiceType.CultistsAid,
                ItemsToReceive = [SecondReceivedItemTpl, FirstReceivedItemTpl, SecondReceivedItemTpl],
                Requirements = new TraderServiceRequirementsModel
                {
                    CompletedQuests = [SuccessQuestId, StartedQuestId, SuccessQuestId]
                }
            },
            new TraderServiceModel
            {
                ServiceType = null,
                Requirements = new TraderServiceRequirementsModel { CompletedQuests = [LaterQuestId] }
            }
        ];
        traders[new MongoId(TraderId)] = trader;

        var service = Assert.Single(catalog.LoadServices());
        Assert.Equal(TraderId, service.TraderId);
        Assert.Equal("CultistsAid", service.ServiceType);
        Assert.Equal([StartedQuestId, SuccessQuestId], service.CompletedQuestIds);
        Assert.Equal([FirstReceivedItemTpl, SecondReceivedItemTpl], service.ItemsToReceive);

        var reward = Assert.Single(index.GetRewardsForQuest(StartedQuestId));
        Assert.Equal("TraderServiceUnlock", reward.Type);
        Assert.Equal("Unlocks the Test Trader service \"CultistsAid:2\"", reward.Label);
    }

    [Fact]
    public void ServiceUnlockIndexRebuildsFromLiveTablesAfterInvalidation()
    {
        var traders = new TradersTable();
        var trader = CreateTrader();
        trader.Services =
        [
            new TraderServiceModel
            {
                ServiceType = TraderServiceType.ZryachiyAid,
                Requirements = new TraderServiceRequirementsModel { CompletedQuests = [StartedQuestId] }
            }
        ];
        traders[new MongoId(TraderId)] = trader;

        var index = new TraderQuestServiceUnlockIndex(
            new TraderServiceCatalog(traders),
            _ => "Test Trader",
            (serviceType, _) => serviceType);

        Assert.Single(index.GetRewardsForQuest(StartedQuestId));

        trader.Services.Add(new TraderServiceModel
        {
            ServiceType = TraderServiceType.ExUsecLoyalty,
            Requirements = new TraderServiceRequirementsModel { CompletedQuests = [LaterQuestId] }
        });

        Assert.Empty(index.GetRewardsForQuest(LaterQuestId));

        index.Invalidate();

        Assert.Single(index.GetRewardsForQuest(LaterQuestId));
    }

    [Fact]
    public void AssortIndexProjectsAllStagesAndTypedSuitMetadataAddedAfterConstruction()
    {
        var traders = new TradersTable();
        var templates = CreateTemplateTable();
        var index = CreateAssortIndex(traders, templates);

        var trader = CreateTrader();
        trader.Assort.Items.Add(new Item
        {
            Id = new MongoId(AssortId),
            Template = new MongoId(ItemTpl)
        });
        trader.Assort.LoyalLevelItems[new MongoId(AssortId)] = 3;
        trader.QuestAssort["started"] = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(AssortId)] = new MongoId(StartedQuestId)
        };
        trader.QuestAssort["success"] = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(AssortId)] = new MongoId(SuccessQuestId)
        };

        var suit = new Suit
        {
            SuiteId = new MongoId(CustomizationId),
            Requirements = new SuitRequirements
            {
                LoyaltyLevel = 2,
                QuestRequirements = [SuitQuestId, StartedQuestId]
            }
        };
        trader.Suits = [suit, suit];
        traders[new MongoId(TraderId)] = trader;

        templates.Customization[new MongoId(CustomizationId)] = new CustomizationItem
        {
            Id = new MongoId(CustomizationId),
            Name = "internal_field_jacket",
            Properties = new CustomizationProperties
            {
                Name = "Field Jacket",
                ShortName = "Jacket",
                ProfileVersions = [],
                Side = ["Savage", "Usec"]
            }
        };

        var expectedAssortLabel = "Unlock purchase of Test Item at Test Trader LL3";
        var startedRewards = index.GetRewardsForQuest(StartedQuestId);
        Assert.Equal(2, startedRewards.Count);
        Assert.Equal("AssortmentUnlock", startedRewards[0].Type);
        Assert.Equal(expectedAssortLabel, startedRewards[0].Label);
        Assert.Equal("CustomizationUnlock", startedRewards[1].Type);
        Assert.Equal(expectedAssortLabel, Assert.Single(index.GetRewardsForQuest(SuccessQuestId)).Label);
        Assert.True(index.TryGetAssortmentUnlockLabel(AssortId.ToUpperInvariant(), out var assortLabel));
        Assert.Equal(expectedAssortLabel, assortLabel);

        var expectedSuitLabel = "[USEC] Unlock purchase of Field Jacket clothing at Test Trader LL2";
        Assert.Equal(expectedSuitLabel, Assert.Single(index.GetRewardsForQuest(SuitQuestId)).Label);
        Assert.True(index.TryGetCustomizationUnlockLabel(CustomizationId.ToUpperInvariant(), out var suitLabel));
        Assert.Equal(expectedSuitLabel, suitLabel);
    }

    [Fact]
    public void AssortUnlockIndexRebuildsFromLiveTablesAfterInvalidation()
    {
        var traders = new TradersTable();
        var trader = CreateTrader();
        trader.Assort.Items.Add(new Item
        {
            Id = new MongoId(AssortId),
            Template = new MongoId(ItemTpl)
        });
        trader.QuestAssort["success"] = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(AssortId)] = new MongoId(SuccessQuestId)
        };
        traders[new MongoId(TraderId)] = trader;

        var index = CreateAssortIndex(traders, CreateTemplateTable());
        Assert.Single(index.GetRewardsForQuest(SuccessQuestId));

        trader.QuestAssort["fail"] = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(AssortId)] = new MongoId(LaterQuestId)
        };

        Assert.Empty(index.GetRewardsForQuest(LaterQuestId));

        index.Invalidate();

        Assert.Single(index.GetRewardsForQuest(LaterQuestId));
    }

    private static TraderQuestAssortUnlockIndex CreateAssortIndex(TradersTable traders, TemplateTable templates)
        => new(
            traders,
            templates,
            _ => "Test Trader",
            itemTpl => itemTpl == ItemTpl ? "Test Item" : itemTpl,
            customizationId => customizationId);

    private static Trader CreateTrader()
        => new()
        {
            Assort = new TraderAssort
            {
                Items = [],
                BarterScheme = [],
                LoyalLevelItems = []
            },
            Base = new TraderBase
            {
                Id = new MongoId(TraderId),
                Name = "test_trader"
            },
            Dialogue = [],
            QuestAssort = [],
            Suits = [],
            Services = []
        };

    private static TemplateTable CreateTemplateTable()
        => new()
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = [],
            CustomAchievements = [],
            LocationServices = null!,
            MainQuestNotes = [],
            MainQuests = null!,
            QuestChains = null!,
            VariableGroups = [],
            QuestVariables = [],
            SubtitleTracks = [],
            Tapes = [],
            Endings = null!,
            LeagueRanks = []
        };
}
