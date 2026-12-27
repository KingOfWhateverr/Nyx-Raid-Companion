using System.Text.Json;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Web.Endpoints;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptItem = SPTarkov.Server.Core.Models.Eft.Common.Tables.Item;

namespace NyxRaidCompanion.Server.Tests;

[Collection("MetadataCache")]
public sealed class RaidBoardOfferMetadataTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string RoublesTpl = "5449016a4bdc2d6f028b456f";

    [Fact]
    public void BuildMetaPayloadIncludesActiveRepeatableTaskRequiredRewardAndBarterCostTplsInOffersAndHandbook()
    {
        RaidBoardUiMetadataHelper.InvalidateCache();
        const string repeatableReqTpl = "660000000000000000000c01";
        const string repeatableRewardTpl = "660000000000000000000c02";
        const string repeatableBarterCostTpl = "660000000000000000000c03";
        const string handbookCategoryId = "5b5f757486f774093e6cb507";
        const string reqAssortId = "660000000000000000000c11";
        const string rewardAssortId = "660000000000000000000c12";

        var jsonUtil = CreateJsonUtil();
        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [$"{PraporId} Nickname"] = "Prapor",
            [$"{repeatableReqTpl} Name"] = "Daily Required Item",
            [$"{repeatableRewardTpl} Name"] = "Daily Reward Item",
            [$"{repeatableBarterCostTpl} Name"] = "Daily Barter Cost Item",
        });

        var templates = CreateEmptyTemplateTable(
            handbook: new HandbookBase
            {
                Categories =
                [
                    new HandbookCategory
                    {
                        Id = new MongoId(handbookCategoryId),
                        Icon = "/files/handbook/icon_gear_components.png",
                    },
                ],
                Items =
                [
                    new HandbookItem { Id = new MongoId(repeatableReqTpl), ParentId = new MongoId(handbookCategoryId), Price = 18_500 },
                    new HandbookItem { Id = new MongoId(repeatableRewardTpl), ParentId = new MongoId(handbookCategoryId), Price = 64_000 },
                    new HandbookItem { Id = new MongoId(repeatableBarterCostTpl), ParentId = new MongoId(handbookCategoryId), Price = 11_200 },
                ],
            });

        var traders = new TradersTable
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Dialogue = [],
                QuestAssort = [],
                Assort = new TraderAssort
                {
                    Items =
                    [
                        new SptItem { Id = new MongoId(reqAssortId), Template = new MongoId(repeatableReqTpl), ParentId = "hideout" },
                        new SptItem { Id = new MongoId(rewardAssortId), Template = new MongoId(repeatableRewardTpl), ParentId = "hideout" },
                    ],
                    BarterScheme = new Dictionary<MongoId, List<List<BarterScheme>>>
                    {
                        [new MongoId(reqAssortId)] =
                        [
                            [new BarterScheme { Template = new MongoId(repeatableBarterCostTpl), Count = 2 }],
                        ],
                        [new MongoId(rewardAssortId)] =
                        [
                            [new BarterScheme { Template = new MongoId(RoublesTpl), Count = 70_000 }],
                        ],
                    },
                    LoyalLevelItems = new Dictionary<MongoId, int>
                    {
                        [new MongoId(reqAssortId)] = 2,
                        [new MongoId(rewardAssortId)] = 3,
                    },
                },
            },
        };

        var rewardJson = $$"""
            {
              "id": "660000000000000000000c21",
              "type": "Item",
              "value": 1,
              "items": [
                {
                  "_id": "660000000000000000000c22",
                  "_tpl": "{{repeatableRewardTpl}}",
                  "upd": { "StackObjectsCount": 1 }
                }
              ]
            }
            """;

        var selectedPmc = new PmcData
        {
            Info = new SptInfo { Nickname = "MetaDaily", Side = "Usec", Level = 28, GameVersion = "standard" },
            RepeatableQuests =
            [
                new PmcDataRepeatableQuest
                {
                    Name = "Daily",
                    ChangeRequirement = [],
                    InactiveQuests = [],
                    ActiveQuests =
                    [
                        Activator.CreateInstance<RepeatableQuest>() with
                        {
                            Id = new MongoId("710000000000000000000201"),
                            CanShowNotificationsInGame = false,
                            TraderId = new MongoId(PraporId),
                            Location = "any",
                            Name = "Daily",
                            Description = string.Empty,
                            Image = string.Empty,
                            Side = "Pmc",
                            Restartable = true,
                            Type = QuestTypeEnum.Completion,
                            ChangeCost = [],
                            Rewards = new Dictionary<string, List<Reward>>
                            {
                                ["Success"] = [jsonUtil.Deserialize<Reward>(rewardJson)!],
                            },
                            Conditions = new QuestConditionTypes
                            {
                                Started = [],
                                AvailableForStart = [],
                                Success = [],
                                Fail = [],
                                AvailableForFinish =
                                [
                                    new QuestCondition
                                    {
                                        Id = new MongoId("720000000000000000000201"),
                                        DynamicLocale = false,
                                        ConditionType = "HandoverItem",
                                        Target = new ListOrT<string>([repeatableReqTpl], null!),
                                        Value = 1d,
                                    },
                                ],
                            },
                        },
                    ],
                },
            ],
        };

        var traderOffersCatalog = new SptTraderAssortOfferCatalog(
            traders,
            static _ => "Prapor",
            displayNames.ItemNameOrTpl,
            templates: templates);
        var handbookCatalog = new HandbookAssetAndPriceCatalog(templates, new ImageRouterService(), new FileUtil());
        var itemTemplateCatalog = new SptItemTemplateCatalog(templates);

        var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
            modVersion: "1.0.0-bc.1",
            tree: CreateEmptyTree("idx-meta-repeatable"),
            indexState: new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, null, null),
            mapLocale: new MapLocaleResolver(localeCatalog),
            traderLocale: new TraderLocaleResolver(localeCatalog),
            traderAvatars: new TraderAvatarResolver(traders, new ImageRouterService(), new FileUtil()),
            displayNameResolver: displayNames,
            traderAssortOffers: traderOffersCatalog,
            handbookCatalog: handbookCatalog,
            selectedPmc: selectedPmc,
            itemTemplateCatalog: itemTemplateCatalog,
            jsonUtil: jsonUtil);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload, RaidBoardEndpointUtilities.JsonOptions));
        var traderOffers = doc.RootElement.GetProperty("traderOffers");
        Assert.True(traderOffers.TryGetProperty(repeatableReqTpl, out var reqOffers));
        Assert.Equal(reqAssortId, Assert.Single(reqOffers.EnumerateArray()).GetProperty("assortId").GetString());
        Assert.True(traderOffers.TryGetProperty(repeatableRewardTpl, out var rewOffers));
        Assert.Equal(rewardAssortId, Assert.Single(rewOffers.EnumerateArray()).GetProperty("assortId").GetString());

        var itemHandbook = doc.RootElement.GetProperty("itemHandbook");
        Assert.True(itemHandbook.TryGetProperty(repeatableReqTpl, out var reqHandbook));
        Assert.Equal(18_500d, reqHandbook.GetProperty("priceRub").GetDouble());
        Assert.True(itemHandbook.TryGetProperty(repeatableRewardTpl, out var rewHandbook));
        Assert.Equal(64_000d, rewHandbook.GetProperty("priceRub").GetDouble());
        Assert.True(itemHandbook.TryGetProperty(repeatableBarterCostTpl, out var costHandbook));
        Assert.Equal(11_200d, costHandbook.GetProperty("priceRub").GetDouble());
    }
}
