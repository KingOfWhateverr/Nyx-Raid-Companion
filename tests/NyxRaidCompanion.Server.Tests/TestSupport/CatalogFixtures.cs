using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptPrestige = SPTarkov.Server.Core.Models.Eft.Common.Tables.Prestige;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class CatalogFixtures
{
    internal static Trader CreateTrader(string traderId, string offerId, string item)
    {
        var id = new MongoId(offerId);
        return new Trader
        {
            Base = new TraderBase { Id = new MongoId(traderId) },
            Dialogue = [],
            QuestAssort = [],
            Assort = new TraderAssort
            {
                Items = [new Item { Id = id, Template = new MongoId(item), ParentId = "hideout" }],
                BarterScheme = new()
                {
                    [id] = [[new BarterScheme { Template = new MongoId("5449016a4bdc2d6f028b456f"), Count = 1000 }]],
                },
                LoyalLevelItems = new() { [id] = 1 },
            },
        };
    }

    internal static Location CreateLocation(string id, string boss, double chance) => new()
    {
        Base = System.Activator.CreateInstance<LocationBase>() with
        {
            Id = id,
            BossLocationSpawn = [new BossLocationSpawn { BossName = boss, BossChance = chance }],
        },
    };

    internal static QuestCondition Counter(string id, double value, params QuestConditionCounterCondition[] conditions) => new()
    {
        Id = new MongoId(id),
        DynamicLocale = false,
        ConditionType = "CounterCreator",
        Value = value,
        Counter = new QuestConditionCounter { Id = default!, Conditions = [.. conditions] },
    };

    internal static Achievement CreateAchievement(string id) => new()
    {
        AssetPath = default!,
        InstantComplete = default!,
        ShowNotificationsInGame = default!,
        ShowProgress = default!,
        prefab = default!,
        Id = new MongoId(id),
        Index = 1,
        ImageUrl = string.Empty,
        Rewards = [],
        Conditions = new AchievementQuestConditionTypes { AvailableForFinish = [] },
        Rarity = "Common",
        Hidden = false,
        ShowConditions = true,
        ProgressBarEnabled = true,
        Side = "All",
    };

    internal static TemplateTable CreateTemplates(SptPrestige? prestige = null) => CreateEmptyTemplateTable() with { Prestige = prestige! };

    internal static SptAchievementCatalog CreateAchievementCatalog(TemplateTable templates, GlobalLocaleDictionary? english = null)
    {
        var (locales, names) = CreateNames(templates, english);
        var rewards = new TaskIndexRewardExtractor(names, new TraderLocaleResolver(locales),
            new HideoutLocaleResolver(locales), new SkillDisplayNameResolver(names));
        return new SptAchievementCatalog(templates, CreateJsonUtil(),
            names, rewards, new MapLocaleResolver(locales));
    }

    internal static (SptLocaleCatalog, SptDisplayNameResolver) CreateNames(TemplateTable templates, GlobalLocaleDictionary? english)
        => CreateLocalizationStack(english ?? [], templates);
}
