using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.MapFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

public sealed class CatalogInvalidationTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string LedxTpl = "5c0530ee86f774697952d952";

    [Fact]
    public void AssortServiceLocationSignalAndHandbookCatalogsRebuildCleanlyAfterInvalidateAndLocaleSwitch()
    {
        const string taskId = "660000000000000000000d01";
        const string assortId1 = "660000000000000000000d11";
        const string assortId2 = "660000000000000000000d12";
        const string handbookCategoryId = "5b5f757486f774093e6cb507";
        const string lateHandbookItemTpl = "660000000000000000000d21";
        const string lateTaskItemTpl = "660000000000000000000d22";

        var jsonUtil = CreateJsonUtil();
        var activeLocale = "en";

        // TraderTaskAssortUnlockIndex rebuilds on locale switch AND after .Invalidate() when TradersTable mutates.
        var handbookItems = new List<HandbookItem>();
        var templates = CreateEmptyTemplateTable(
            handbook: new HandbookBase
            {
                Categories =
                [
                    new HandbookCategory
                    {
                        Id = new MongoId(handbookCategoryId),
                        Icon = "/files/handbook/icon_barter_valuables.png",
                    },
                ],
                Items = handbookItems,
            });
        templates.Items[new MongoId(lateTaskItemTpl)] = new TemplateItem
        {
            Id = new MongoId(lateTaskItemTpl),
            Type = "Item",
            Properties = new TemplateItemProperties { QuestItem = true },
        };

        var assortItems = new List<SptItem>
        {
            new() { Id = new MongoId(assortId1), Template = new MongoId(SalewaTpl), ParentId = "hideout" },
        };
        var successQuestAssort = new Dictionary<MongoId, MongoId>
        {
            [new MongoId(assortId1)] = new MongoId(taskId),
        };
        var loyalLevels = new Dictionary<MongoId, int>
        {
            [new MongoId(assortId1)] = 2,
        };
        var servicesList = new List<TraderServiceModel>
        {
            jsonUtil.Deserialize<TraderServiceModel>($$"""
                {
                  "serviceType": "ExUsecLoyalty",
                  "itemsToReceive": [],
                  "requirements": {
                    "completedQuests": ["{{taskId}}"]
                  }
                }
                """)!,
        };

        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                Assort = new TraderAssort
                {
                    Items = assortItems,
                    LoyalLevelItems = loyalLevels,
                },
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>
                {
                    ["success"] = successQuestAssort,
                },
                Services = servicesList,
            },
        };

        var assortIndex = new TraderTaskAssortUnlockIndex(
            traders,
            templates,
            traderNameResolver: _ => activeLocale == "ru" ? "Прапор" : "Prapor",
            itemNameResolver: tpl => tpl == SalewaTpl ? "Salewa" : "LEDX",
            customizationNameResolver: static id => id,
            localeCodeProvider: () => activeLocale);

        var enAssortReward = Assert.Single(assortIndex.GetRewardsForTask(taskId));
        Assert.Equal(ServerPhraseCatalog.Format("en", "reward.assortment_unlock_full", "Salewa", "Prapor", 2), enAssortReward.Label);

        // Locale switch rebuilds automatically without stale English cache.
        activeLocale = "ru";
        var ruAssortReward = Assert.Single(assortIndex.GetRewardsForTask(taskId));
        Assert.Equal(ServerPhraseCatalog.Format("ru", "reward.assortment_unlock_full", "Salewa", "Прапор", 2), ruAssortReward.Label);
        Assert.NotEqual(enAssortReward.Label, ruAssortReward.Label);

        // Mutating TradersTable within the same locale stays cached until .Invalidate() is called.
        assortItems.Add(new SptItem { Id = new MongoId(assortId2), Template = new MongoId(LedxTpl), ParentId = "hideout" });
        successQuestAssort[new MongoId(assortId2)] = new MongoId(taskId);
        loyalLevels[new MongoId(assortId2)] = 4;
        Assert.Single(assortIndex.GetRewardsForTask(taskId));

        assortIndex.Invalidate();
        Assert.Equal(2, assortIndex.GetRewardsForTask(taskId).Count);

        // TraderTaskServiceUnlockIndex rebuilds on locale switch AND after .Invalidate() when services mutate.
        activeLocale = "en";
        var serviceLabelResolver = new TraderServiceRewardLabelResolver();
        var serviceIndex = new TraderTaskServiceUnlockIndex(
            new TraderServiceCatalog(traders),
            traderNameResolver: _ => activeLocale == "fr" ? "Prapor_FR" : "Prapor",
            serviceLabelResolver: (svcType, items) => serviceLabelResolver.ResolveServiceLabel(svcType, items, static id => id, activeLocale),
            localeCodeProvider: () => activeLocale);

        var enServiceReward = Assert.Single(serviceIndex.GetRewardsForTask(taskId));
        Assert.Contains("Rogue support", enServiceReward.Label, StringComparison.Ordinal);

        activeLocale = "fr";
        var frServiceReward = Assert.Single(serviceIndex.GetRewardsForTask(taskId));
        Assert.NotEqual(enServiceReward.Label, frServiceReward.Label);
        Assert.Contains("Prapor_FR", frServiceReward.Label, StringComparison.Ordinal);

        servicesList.Add(jsonUtil.Deserialize<TraderServiceModel>($$"""
            {
              "serviceType": "CultistsAid",
              "itemsToReceive": [],
              "requirements": {
                "completedQuests": ["{{taskId}}"]
              }
            }
            """)!);
        Assert.Single(serviceIndex.GetRewardsForTask(taskId));

        serviceIndex.Invalidate();
        Assert.Equal(2, serviceIndex.GetRewardsForTask(taskId).Count);

        // SptLocationMapSignalCatalog rebuilds cleanly after .Invalidate().
        var (_, displayNames) = CreateLocalizationStack(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            templates);
        var exits = new List<Exit> { new() { ExfiltrationTime = default!, Id = default!, Name = "ZB-1011" } };
        var bosses = new List<BossLocationSpawn>();
        var forcedSpawns = new List<Spawnpoint>();
        var bigmap = new Location
        {
            Base = Activator.CreateInstance<LocationBase>() with
            {
                Id = "bigmap",
                Exits = exits,
                BossLocationSpawn = bosses,
            },
            LooseLoot = new LazyLoad<LooseLoot>(
                () => new LooseLoot
                {
                    Spawnpoints = [],
                    SpawnpointsForced = forcedSpawns,
                },
                cacheValue: false),
        };
        var locationTable = CreateLocationTable(bigmap: bigmap);
        var signalCatalog = new SptLocationMapSignalCatalog(locationTable, displayNames);

        Assert.True(signalCatalog.TryGetMapsForExtract("ZB-1011", out _));
        Assert.False(signalCatalog.TryGetMapsForExtract("LateModExtract", out _));
        Assert.False(signalCatalog.TryGetMapsForBossRole("bossPartisan", out _));
        Assert.False(signalCatalog.TryGetMapsForTaskItemTpl(lateTaskItemTpl, out _));

        exits.Add(new Exit { ExfiltrationTime = default!, Id = default!, Name = "LateModExtract" });
        bosses.Add(new BossLocationSpawn { BossName = "bossPartisan", BossChance = 25 });
        forcedSpawns.Add(new Spawnpoint
        {
            Template = new SpawnpointTemplate
            {
                Id = default!,
                IsContainer = default!,
                UseGravity = default!,
                RandomRotation = default!,
                Position = default!,
                Rotation = default!,
                IsAlwaysSpawn = default!,
                IsGroupPosition = default!,
                GroupPositions = [],
                Items =
                [
                    new SptLootItem
                    {
                        Id = new MongoId("660000000000000000000d99"),
                        Template = new MongoId(lateTaskItemTpl),
                    },
                ],
            },
        });

        // Cached snapshot holds pre-mutation signals until Invalidate() is called.
        Assert.False(signalCatalog.TryGetMapsForExtract("LateModExtract", out _));

        signalCatalog.Invalidate();
        Assert.True(signalCatalog.TryGetMapsForExtract("LateModExtract", out var extractMaps));
        Assert.Equal(["bigmap"], extractMaps);
        Assert.True(signalCatalog.TryGetMapsForBossRole("bossPartisan", out var bossMaps));
        Assert.Equal(["bigmap"], bossMaps);
        Assert.True(signalCatalog.TryGetMapsForTaskItemTpl(lateTaskItemTpl, out var itemMaps));
        Assert.Equal(["bigmap"], itemMaps);

        // HandbookAssetAndPriceCatalog rebuilds cleanly after .Invalidate().
        var handbookCatalog = new HandbookAssetAndPriceCatalog(templates, new ImageRouterService(), new FileUtil());
        Assert.False(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out _));

        handbookItems.Add(new HandbookItem
        {
            Id = new MongoId(lateHandbookItemTpl),
            ParentId = new MongoId(handbookCategoryId),
            Price = 42_500d,
        });
        Assert.True(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out _));

        handbookCatalog.Invalidate();
        Assert.True(handbookCatalog.TryGetItemMetadata(lateHandbookItemTpl, out var rebuiltMeta));
        Assert.Equal("icon_barter_valuables.png", rebuiltMeta!.IconFileName);
        Assert.Equal(42_500d, rebuiltMeta.PriceRub);
    }
}
