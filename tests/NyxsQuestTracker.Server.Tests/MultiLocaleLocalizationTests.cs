using System.Collections.Frozen;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using NyxsQuestTracker.Server.Web.Endpoints;
using NyxsQuestTracker.Server.Web.Ui;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Services;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxsQuestTracker.Server.Tests;

public sealed class MultiLocaleLocalizationTests
{
    private const string QuestId = "111111111111111111111111";
    private const string AssortId = "222222222222222222222222";
    private const string ItemTpl = "333333333333333333333333";

    [Theory]
    [InlineData("ru", "Русский", "Главный квест")]
    [InlineData("jp", "日本語", "メインタスク")]
    [InlineData("ge", "Deutsch", "Hauptquest")]
    [InlineData("ch", "简体中文", "主线任务")]
    public void LocaleCatalogLoadsNonEnglishLocalesWithPerKeyFallbackAndPreservesEnglish(
        string localeCode,
        string languageName,
        string localizedQuestName)
    {
        var tempDirectory = CreateTempDirectory("nqt-locale-catalog");
        try
        {
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["quest.main.name"] = "English Main Quest",
                    ["modded.quest.name"] = "Modded Quest Only In English",
                    ["quest.blank.desc"] = "English fallback description"
                },
                [localeCode] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["quest.main.name"] = localizedQuestName,
                    ["quest.blank.desc"] = "   "
                }
            };
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                [localeCode] = languageName
            };

            var stack = CreateLocaleStack(localesByCode, languages, initialLocale: localeCode, tempDirectory);

            Assert.Equal(localeCode, stack.LocaleCatalog.ActiveLocaleCode);
            Assert.True(stack.LocaleCatalog.TryGetGlobalLocaleValue("quest.main.name", out var mainValue));
            Assert.Equal(localizedQuestName, mainValue);

            Assert.True(stack.LocaleCatalog.TryGetGlobalLocaleValue("modded.quest.name", out var fallbackValue));
            Assert.Equal("Modded Quest Only In English", fallbackValue);

            Assert.True(stack.LocaleCatalog.TryGetGlobalLocaleValue("quest.blank.desc", out var blankFallback));
            Assert.Equal("English fallback description", blankFallback);

            Assert.True(stack.LocaleCatalog.TryGetEnglishGlobalLocaleValue("quest.main.name", out var englishMain));
            Assert.Equal("English Main Quest", englishMain);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void ObjectiveMapFinalizerResolvesCustomsFromEnglishLocaleKeyWhenActiveLocaleIsRussian()
    {
        Assert.True(MapLocaleTextMatcher.TryMatchSingleCanonicalMap("Eliminate Scavs on Customs", out var matchedEnglish));
        Assert.Equal("bigmap", matchedEnglish);
        Assert.False(MapLocaleTextMatcher.TryMatchSingleCanonicalMap("Убить Диких на Таможне", out _));

        var tempDirectory = CreateTempDirectory("nqt-locale-map");
        try
        {
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cond1"] = "Eliminate Scavs on Customs",
                    ["cond2 description"] = "Eliminate Scavs on Customs",
                    ["bigmap"] = "Customs"
                },
                ["ru"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["cond1"] = "Убить Диких на Таможне",
                    ["cond2 description"] = "Убить Диких на Таможне",
                    ["bigmap"] = "Таможня"
                }
            };
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                ["ru"] = "Русский"
            };

            // 1. Russian locale: localized display text + English locale-key fallback -> bigmap ("Таможня").
            var ruStack = CreateLocaleStack(localesByCode, languages, initialLocale: "ru", IOPath.Combine(tempDirectory, "ru"));
            var ruBuilder = CreateQuestIndexBuilderForMapFinalizer(ruStack);

            var rawObjective = new QuestIndexObjectiveDto(
                RootConditionId: "root1",
                RootConditionType: "CounterCreator",
                Leaves:
                [
                    CreateKillsLeaf("cond1"),
                    CreateKillsLeaf("cond2")
                ]);

            var ruPopulated = ruBuilder.PopulateObjectiveTexts("q-customs", [rawObjective], new Dictionary<string, string?>(), isFailObjectiveSet: false);
            var ruFinalized = ruBuilder.FinalizeObjectives("q-customs", "any", ruPopulated, new MapResolutionCounters());
            var ruLeaves = Assert.Single(ruFinalized).Leaves;

            Assert.Equal("cond1", ruLeaves[0].ObjectiveLocaleKey);
            Assert.Equal("Убить Диких на Таможне", ruLeaves[0].ObjectiveText);
            Assert.Equal("bigmap", ruLeaves[0].Map?.Id);
            Assert.Equal("Таможня", ruLeaves[0].Map?.Name);
            Assert.Equal(MapSource.LocaleHint, ruLeaves[0].Map?.Source);
            Assert.Equal(ObjectiveResolutionState.Resolved, ruLeaves[0].Resolution);

            Assert.Equal("cond2 description", ruLeaves[1].ObjectiveLocaleKey);
            Assert.Equal("Убить Диких на Таможне", ruLeaves[1].ObjectiveText);
            Assert.Equal("bigmap", ruLeaves[1].Map?.Id);
            Assert.Equal("Таможня", ruLeaves[1].Map?.Name);
            Assert.Equal(MapSource.LocaleHint, ruLeaves[1].Map?.Source);

            // Also verify direct FinalizeObjectives when ObjectiveLocaleKey is absent and only ConditionId + Russian ObjectiveText are set.
            var directLeaf = CreateKillsLeaf("cond2") with { ObjectiveText = "Убить Диких на Таможне" };
            var directFinalized = ruBuilder.FinalizeObjectives(
                "q-customs-direct",
                "any",
                [new QuestIndexObjectiveDto("root2", "CounterCreator", [directLeaf])],
                new MapResolutionCounters());
            var resolvedDirect = Assert.Single(Assert.Single(directFinalized).Leaves);
            Assert.Equal("bigmap", resolvedDirect.Map?.Id);
            Assert.Equal("Таможня", resolvedDirect.Map?.Name);
            Assert.Equal(MapSource.LocaleHint, resolvedDirect.Map?.Source);

            // 2. English locale produces the exact same canonical map ID and source.
            var enStack = CreateLocaleStack(localesByCode, languages, initialLocale: "en", IOPath.Combine(tempDirectory, "en"));
            var enBuilder = CreateQuestIndexBuilderForMapFinalizer(enStack);
            var enPopulated = enBuilder.PopulateObjectiveTexts("q-customs", [rawObjective], new Dictionary<string, string?>(), isFailObjectiveSet: false);
            var enFinalized = enBuilder.FinalizeObjectives("q-customs", "any", enPopulated, new MapResolutionCounters());
            var enLeaf = Assert.Single(enFinalized).Leaves[0];

            Assert.Equal("Eliminate Scavs on Customs", enLeaf.ObjectiveText);
            Assert.Equal("bigmap", enLeaf.Map?.Id);
            Assert.Equal("Customs", enLeaf.Map?.Name);
            Assert.Equal(MapSource.LocaleHint, enLeaf.Map?.Source);
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Theory]
    [InlineData("ru", "Завод")]
    [InlineData("ch", "工厂")]
    public void UiMetadataHelperKeepsCanonicalAsciiTraderSlugsAndResolvesLocalizedFactoryName(
        string localeCode,
        string expectedFactoryName)
    {
        var tempDirectory = CreateTempDirectory($"nqt-meta-locale-{localeCode}");
        try
        {
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["factory4_day"] = "Factory",
                    [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Prapor",
                    [$"{TraderIdentityRegistry.Mechanic} Nickname"] = "Mechanic",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "Lightkeeper",
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "BTR Driver",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "Ref"
                },
                ["ru"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["factory4_day"] = "Завод",
                    [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Прапор",
                    [$"{TraderIdentityRegistry.Mechanic} Nickname"] = "Механик",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "Смотритель",
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "Водитель БТР",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "Реф"
                },
                ["ch"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["factory4_day"] = "工厂",
                    [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Prapor",
                    [$"{TraderIdentityRegistry.Mechanic} Nickname"] = "Mechanic",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "Lightkeeper",
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "BTR Driver",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "Ref"
                }
            };
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                ["ru"] = "Русский",
                ["ch"] = "简体中文"
            };

            var stack = CreateLocaleStack(localesByCode, languages, initialLocale: localeCode, tempDirectory);
            var mapLocale = new MapLocaleResolver(stack.LocaleCatalog);
            var traderLocale = new TraderLocaleResolver(stack.LocaleCatalog);
            var traderAvatars = new TraderAvatarResolver(stack.Traders, new ImageRouterService(), new FileUtil());

            var tree = new QuestTreeIndexResponseDto(
                ApiVersion: "2",
                IndexVersion: "idx-locale",
                GeneratedAtUtc: "2026-01-01T00:00:00Z",
                BuildDurationMs: 1,
                Stats: new QuestTreeIndexStatsDto(6, 0, 0, 0),
                Traders:
                [
                    new QuestTreeTraderDto(TraderIdentityRegistry.Prapor, "Прапор", []),
                    new QuestTreeTraderDto(TraderIdentityRegistry.Mechanic, "Механик", []),
                    new QuestTreeTraderDto(TraderIdentityRegistry.Lightkeeper, "Смотритель", []),
                    new QuestTreeTraderDto(TraderIdentityRegistry.BtrDriver, "Водитель БТР", []),
                    new QuestTreeTraderDto(TraderIdentityRegistry.Ref, "Реф", []),
                    new QuestTreeTraderDto("mod-nonascii-01", "Торговец", [])
                ]);

            var indexState = new QuestIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null);
            var payload = QuestBoardUiMetadataHelper.BuildMetaPayload(
                "0.1.0",
                tree,
                indexState,
                mapLocale,
                traderLocale,
                traderAvatars,
                stack.DisplayNameResolver);

            var json = JsonSerializer.Serialize(payload, QuestBoardEndpointUtilities.DumpJsonOptions);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            Assert.Equal(localeCode, root.GetProperty("localeCode").GetString());

            var traders = root.GetProperty("traders")
                .EnumerateArray()
                .ToDictionary(t => t.GetProperty("traderId").GetString()!, t => t);

            Assert.Equal("prapor", traders[TraderIdentityRegistry.Prapor].GetProperty("slug").GetString());
            Assert.Equal("mechanic", traders[TraderIdentityRegistry.Mechanic].GetProperty("slug").GetString());
            Assert.Equal("lightkeeper", traders[TraderIdentityRegistry.Lightkeeper].GetProperty("slug").GetString());
            Assert.Equal("btr-driver", traders[TraderIdentityRegistry.BtrDriver].GetProperty("slug").GetString());
            Assert.Equal("ref", traders[TraderIdentityRegistry.Ref].GetProperty("slug").GetString());
            Assert.Equal("trader-mod-nonascii-01", traders["mod-nonascii-01"].GetProperty("slug").GetString());

            Assert.Equal("Прапор", traders[TraderIdentityRegistry.Prapor].GetProperty("name").GetString());
            Assert.Equal("Смотритель", traders[TraderIdentityRegistry.Lightkeeper].GetProperty("name").GetString());
            Assert.Equal("Водитель БТР", traders[TraderIdentityRegistry.BtrDriver].GetProperty("name").GetString());
            Assert.Equal("Реф", traders[TraderIdentityRegistry.Ref].GetProperty("name").GetString());

            var maps = root.GetProperty("maps")
                .EnumerateArray()
                .ToDictionary(m => m.GetProperty("mapId").GetString()!, m => m);
            var factoryName = maps["factory4_day"].GetProperty("name").GetString();
            Assert.Equal(expectedFactoryName, factoryName);
            Assert.NotEqual("Factory", factoryName);
            Assert.Equal(expectedFactoryName, mapLocale.GetDisplayName("factory4_day"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void TraderLocaleResolverPreservesRussianBtrAndNormalizesRawTokensSafely()
    {
        var tempDirectory = CreateTempDirectory("nqt-trader-locale");
        try
        {
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "BTR",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "caretaker",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "arena"
                },
                ["ru"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "Водитель БТР",
                    ["btr-short Nickname"] = "БТР",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "Смотритель",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "Реф"
                },
                ["fr"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "BTR",
                    [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "caretaker",
                    [$"{TraderIdentityRegistry.Ref} Nickname"] = "arena"
                }
            };
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = "English",
                ["ru"] = "Русский",
                ["fr"] = "Français"
            };

            var ruStack = CreateLocaleStack(localesByCode, languages, initialLocale: "ru", IOPath.Combine(tempDirectory, "ru"));
            var ruResolver = new TraderLocaleResolver(ruStack.LocaleCatalog);
            Assert.Equal("Водитель БТР", ruResolver.GetNickname(TraderIdentityRegistry.BtrDriver));
            Assert.Equal("БТР", ruResolver.GetNickname("btr-short"));
            Assert.Equal("Смотритель", ruResolver.GetNickname(TraderIdentityRegistry.Lightkeeper));
            Assert.Equal("Реф", ruResolver.GetNickname(TraderIdentityRegistry.Ref));
            Assert.Equal("(Неизвестный торговец)", ruResolver.GetNickname(null));

            var enStack = CreateLocaleStack(localesByCode, languages, initialLocale: "en", IOPath.Combine(tempDirectory, "en"));
            var enResolver = new TraderLocaleResolver(enStack.LocaleCatalog);
            Assert.Equal("BTR Driver", enResolver.GetNickname(TraderIdentityRegistry.BtrDriver));
            Assert.Equal("Lightkeeper", enResolver.GetNickname(TraderIdentityRegistry.Lightkeeper));
            Assert.Equal("Ref", enResolver.GetNickname(TraderIdentityRegistry.Ref));
            Assert.Equal("(Unknown trader)", enResolver.GetNickname(" "));

            var frStack = CreateLocaleStack(localesByCode, languages, initialLocale: "fr", IOPath.Combine(tempDirectory, "fr"));
            var frResolver = new TraderLocaleResolver(frStack.LocaleCatalog);
            Assert.Equal("BTR", frResolver.GetNickname(TraderIdentityRegistry.BtrDriver));
            Assert.Equal("Lightkeeper", frResolver.GetNickname(TraderIdentityRegistry.Lightkeeper));
            Assert.Equal("Ref", frResolver.GetNickname(TraderIdentityRegistry.Ref));

            Assert.Equal("BTR Driver", TraderLocaleResolver.NormalizeSpecialNickname("BTR", "en"));
            Assert.Equal("BTR", TraderLocaleResolver.NormalizeSpecialNickname("BTR", "ru"));
            Assert.Equal("БТР", TraderLocaleResolver.NormalizeSpecialNickname("БТР", "ru"));
            Assert.Equal("Водитель БТР", TraderLocaleResolver.NormalizeSpecialNickname("Водитель БТР", "ru"));
            Assert.Equal("Lightkeeper", TraderLocaleResolver.NormalizeSpecialNickname("caretaker", "ru"));
            Assert.Equal("Ref", TraderLocaleResolver.NormalizeSpecialNickname("arena", "ru"));
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public void ServerPhraseCatalogHasCompleteNonEmptyTranslationsAcrossAll17SptLocales()
    {
        string[] expectedLocales =
        [
            "ch", "cz", "en", "es", "es-mx", "fr", "ge", "hu", "it",
            "jp", "kr", "pl", "po", "ro", "ru", "sk", "tu"
        ];

        Assert.Equal(17, ServerPhraseCatalog.SupportedLocaleCodes.Count);
        Assert.Equal(
            expectedLocales.OrderBy(static c => c, StringComparer.OrdinalIgnoreCase),
            ServerPhraseCatalog.SupportedLocaleCodes.OrderBy(static c => c, StringComparer.OrdinalIgnoreCase));

        var englishField = typeof(ServerPhraseCatalog).GetField("s_english", BindingFlags.NonPublic | BindingFlags.Static);
        var translationsField = typeof(ServerPhraseCatalog).GetField("s_translations", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(englishField);
        Assert.NotNull(translationsField);

        var englishTable = Assert.IsAssignableFrom<FrozenDictionary<string, string>>(englishField.GetValue(null));
        var translationsTable = Assert.IsAssignableFrom<FrozenDictionary<string, FrozenDictionary<string, string>>>(translationsField.GetValue(null));

        Assert.Equal(63, englishTable.Count);

        foreach (var localeCode in expectedLocales)
        {
            Assert.True(translationsTable.TryGetValue(localeCode, out var localeTable), $"Locale '{localeCode}' missing from ServerPhraseCatalog.");
            Assert.NotNull(localeTable);
            Assert.Equal(
                englishTable.Keys.OrderBy(static k => k, StringComparer.Ordinal),
                localeTable.Keys.OrderBy(static k => k, StringComparer.Ordinal));

            foreach (var (key, englishTemplate) in englishTable)
            {
                Assert.True(localeTable.TryGetValue(key, out var localizedTemplate), $"Missing key '{key}' in locale '{localeCode}'.");
                Assert.False(string.IsNullOrWhiteSpace(localizedTemplate), $"Empty phrase '{key}' in locale '{localeCode}'.");
                Assert.Equal(localizedTemplate, ServerPhraseCatalog.Get(localeCode, key));
                Assert.NotEqual(key, localizedTemplate);

                foreach (var placeholder in new[] { "{0}", "{1}", "{2}" })
                {
                    if (englishTemplate.Contains(placeholder, StringComparison.Ordinal))
                    {
                        Assert.Contains(placeholder, localizedTemplate, StringComparison.Ordinal);
                    }
                }

                var formatted = ServerPhraseCatalog.Format(localeCode, key, "Arg0", "Arg1", 2);
                Assert.False(string.IsNullOrWhiteSpace(formatted));
            }
        }

        Assert.Equal("ru", ServerPhraseCatalog.NormalizeLocaleCode(" RU "));
        Assert.Equal("es-mx", ServerPhraseCatalog.NormalizeLocaleCode("ES-MX"));
        Assert.Equal("en", ServerPhraseCatalog.NormalizeLocaleCode("unknown-locale"));
        Assert.Equal("en", ServerPhraseCatalog.NormalizeLocaleCode(null));
    }

    [Fact]
    public async Task HandleLocaleGetAndPostDiscoverLanguagesSwitchCaseInsensitivelyRejectUnsupportedAndInvalidateCaches()
    {
        var tempDirectory = CreateTempDirectory("nqt-locale-ep");
        var logger = CreateNoopLogger();
        var runtimeState = new QuestIndexRuntimeState();
        var warmupService = new QuestIndexWarmupService(runtimeState, null!, null!, logger);
        var provider = new QuestIndexProvider(runtimeState, null!, null!, warmupService, null!);

        try
        {
            var localesByCode = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{ItemTpl} Name"] = "Salewa",
                    [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Prapor",
                    ["hideout_area_10_name"] = "Workbench",
                    ["quest.sample"] = "English Sample"
                },
                ["ru"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [$"{ItemTpl} Name"] = "Салева",
                    [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Прапор",
                    ["hideout_area_10_name"] = "Верстак",
                    ["quest.sample"] = "Русский пример"
                },
                ["jp"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["quest.sample"] = "日本語サンプル"
                },
                ["ge"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["quest.sample"] = "Deutsches Beispiel"
                },
                ["ch"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["quest.sample"] = "中文示例"
                }
            };
            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["ru"] = "Русский",
                ["en"] = "English",
                ["ch"] = "简体中文",
                ["jp"] = "日本語",
                ["ge"] = "Deutsch"
            };

            var stack = CreateLocaleStack(localesByCode, languages, initialLocale: "en", tempDirectory);

            var prapor = new Trader
            {
                Assort = new TraderAssort
                {
                    Items = [new Item { Id = new MongoId(AssortId), Template = new MongoId(ItemTpl) }],
                    BarterScheme = [],
                    LoyalLevelItems = new Dictionary<MongoId, int> { [new MongoId(AssortId)] = 2 }
                },
                Base = new TraderBase { Id = new MongoId(TraderIdentityRegistry.Prapor), Nickname = "Prapor" },
                Dialogue = [],
                QuestAssort = new Dictionary<string, Dictionary<MongoId, MongoId>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["success"] = new Dictionary<MongoId, MongoId> { [new MongoId(AssortId)] = new MongoId(QuestId) }
                },
                Suits = [],
                Services =
                [
                    new TraderServiceModel
                    {
                        ServiceType = TraderServiceType.CultistsAid,
                        Requirements = new TraderServiceRequirementsModel { CompletedQuests = [QuestId] }
                    }
                ]
            };
            stack.Traders[new MongoId(TraderIdentityRegistry.Prapor)] = prapor;

            var hideout = new HideoutTable
            {
                Areas = [],
                CustomAreas = [],
                Customisation = null!,
                Production = new HideoutProductionData
                {
                    Recipes =
                    [
                        new HideoutProduction
                        {
                            Id = new MongoId("444444444444444444444444"),
                            AreaType = HideoutAreas.Workbench,
                            Requirements =
                            [
                                new Requirement { AreaType = (int)HideoutAreas.Workbench, RequiredLevel = 2, Type = "Area" },
                                new Requirement { QuestId = new MongoId(QuestId), Type = "QuestComplete" }
                            ],
                            EndProduct = new MongoId(ItemTpl),
                            Count = 1,
                            ProductionTime = 60,
                            IsEncoded = false,
                            Locked = false,
                            NeedFuelForAllProductionTime = false,
                            Continuous = false,
                            ProductionLimitCount = 0,
                            IsCodeProduction = false
                        }
                    ],
                    ScavRecipes = [],
                    CultistRecipes = []
                },
                Settings = null!,
                Qte = []
            };

            var phraseCatalog = new ServerPhraseCatalog(stack.LocaleCatalog);
            var traderLocale = new TraderLocaleResolver(stack.LocaleCatalog);
            var assortUnlockIndex = new TraderQuestAssortUnlockIndex(
                logger,
                traderLocale,
                stack.DisplayNameResolver,
                stack.Traders,
                stack.Templates,
                phraseCatalog);
            var serviceUnlockIndex = new TraderQuestServiceUnlockIndex(
                logger,
                new TraderServiceCatalog(stack.Traders),
                new TraderServiceRewardLabelResolver(phraseCatalog),
                traderLocale,
                stack.DisplayNameResolver,
                phraseCatalog);
            var hideoutProductionUnlockIndex = new HideoutQuestProductionUnlockIndex(
                logger,
                new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])),
                new HideoutLocaleResolver(stack.LocaleCatalog),
                stack.DisplayNameResolver);
            var snapshotCache = new QuestBoardSnapshotCache();

            // Prime every cache in "en" prior to switching locale.
            Assert.Equal(
                "Unlock purchase of Salewa at Prapor LL2",
                Assert.Single(assortUnlockIndex.GetRewardsForQuest(QuestId)).Label);
            Assert.Equal(
                "Unlocks the Prapor service \"Sacred Amulet\"",
                Assert.Single(serviceUnlockIndex.GetRewardsForQuest(QuestId)).Label);
            Assert.Equal(
                "Unlock craft for Salewa at Workbench level 2",
                Assert.Single(hideoutProductionUnlockIndex.GetRewardsForQuest(QuestId)).Label);
            var cachedBefore = new object();
            Assert.Same(cachedBefore, snapshotCache.GetOrCreate("status", "p1", TimeSpan.FromMinutes(10), () => cachedBefore));

            var services = new ServiceCollection();
            services.AddSingleton(stack.SettingsStore);
            services.AddSingleton(stack.Discovery);
            services.AddSingleton(stack.LocaleCatalog);
            services.AddSingleton(assortUnlockIndex);
            services.AddSingleton(serviceUnlockIndex);
            services.AddSingleton(hideoutProductionUnlockIndex);
            services.AddSingleton(snapshotCache);
            services.AddSingleton(provider);
            using var serviceProvider = services.BuildServiceProvider();

            // 1. GET enables all discovered locales and exposes full language list.
            var getContext = CreateGetContext(serviceProvider);
            await QuestBoardSettingsEndpoints.HandleLocaleGetAsync(getContext, logger);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            Assert.Equal("no-store", getContext.Response.Headers.CacheControl.ToString());
            using (var getDoc = ReadResponseJson(getContext))
            {
                var root = getDoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal("en", root.GetProperty("currentLocaleCode").GetString());

                var available = root.GetProperty("availableLocaleCodes").EnumerateArray().Select(x => x.GetString()!).ToArray();
                var enabled = root.GetProperty("enabledLocaleCodes").EnumerateArray().Select(x => x.GetString()!).ToArray();
                Assert.Equal(["ch", "en", "ge", "jp", "ru"], available);
                Assert.Equal(available, enabled);

                var langMap = root.GetProperty("languages")
                    .EnumerateArray()
                    .ToDictionary(x => x.GetProperty("code").GetString()!, x => x.GetProperty("name").GetString()!);
                Assert.Equal(5, langMap.Count);
                Assert.Equal("Русский", langMap["ru"]);
                Assert.Equal("日本語", langMap["jp"]);
                Assert.Equal("Deutsch", langMap["ge"]);
                Assert.Equal("简体中文", langMap["ch"]);
            }

            // 2. Unsupported locale returns 400 unsupported_locale and preserves caches/settings.
            var invalidContext = CreateJsonPostContext(serviceProvider, """{"localeCode":"xx"}""");
            await QuestBoardSettingsEndpoints.HandleLocalePostAsync(invalidContext, logger);

            Assert.Equal(StatusCodes.Status400BadRequest, invalidContext.Response.StatusCode);
            Assert.Equal("no-store", invalidContext.Response.Headers.CacheControl.ToString());
            using (var invalidDoc = ReadResponseJson(invalidContext))
            {
                Assert.False(invalidDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("unsupported_locale", invalidDoc.RootElement.GetProperty("error").GetString());
            }

            Assert.Equal("en", stack.SettingsStore.Get().LocaleCode);
            Assert.Equal("en", stack.LocaleCatalog.ActiveLocaleCode);
            Assert.Same(cachedBefore, snapshotCache.GetOrCreate("status", "p1", TimeSpan.FromMinutes(10), () => new object()));

            // 3. Valid case-insensitive switch persists canonical locale, refreshes catalog, invalidates caches, and triggers rebuild.
            var postContext = CreateJsonPostContext(serviceProvider, """{"localeCode":" RU "}""");
            await QuestBoardSettingsEndpoints.HandleLocalePostAsync(postContext, logger);
            await provider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, postContext.Response.StatusCode);
            Assert.Equal("no-store", postContext.Response.Headers.CacheControl.ToString());
            using (var postDoc = ReadResponseJson(postContext))
            {
                var root = postDoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal("ru", root.GetProperty("localeCode").GetString());
                Assert.True(root.GetProperty("kicked").GetBoolean());
            }

            Assert.Equal("ru", stack.SettingsStore.Get().LocaleCode);
            Assert.Equal("ru", stack.LocaleCatalog.ActiveLocaleCode);
            Assert.True(stack.LocaleCatalog.TryGetGlobalLocaleValue("quest.sample", out var refreshedSample));
            Assert.Equal("Русский пример", refreshedSample);

            var reloadedStore = new LocaleSettingsStore(
                logger,
                stack.Discovery,
                desiredLocaleProvider: null,
                IOPath.Combine(tempDirectory, "locale.json"));
            Assert.Equal("ru", reloadedStore.Get().LocaleCode);

            Assert.Equal(
                "Открывает покупку Салева у Прапор LL2",
                Assert.Single(assortUnlockIndex.GetRewardsForQuest(QuestId)).Label);
            Assert.Equal(
                "Открывает услугу Прапор «Священный амулет»",
                Assert.Single(serviceUnlockIndex.GetRewardsForQuest(QuestId)).Label);
            Assert.Equal(
                "Открывает крафт Салева в Верстак (ур. 2)",
                Assert.Single(hideoutProductionUnlockIndex.GetRewardsForQuest(QuestId)).Label);

            var replacement = new object();
            var afterClear = snapshotCache.GetOrCreate("status", "p1", TimeSpan.FromMinutes(10), () => replacement);
            Assert.NotSame(cachedBefore, afterClear);
            Assert.Same(replacement, afterClear);
        }
        finally
        {
            await provider.CurrentBackgroundWork;
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    [Fact]
    public async Task HandleLocaleGetFallsBackToEnglishWhenNoLanguagesAreDiscovered()
    {
        var tempDirectory = CreateTempDirectory("nqt-locale-empty");
        var logger = CreateNoopLogger();
        try
        {
            var stack = CreateLocaleStack(
                new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["en"] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                initialLocale: "en",
                tempDirectory);

            var services = new ServiceCollection();
            services.AddSingleton(stack.SettingsStore);
            services.AddSingleton(stack.Discovery);
            using var serviceProvider = services.BuildServiceProvider();

            var getContext = CreateGetContext(serviceProvider);
            await QuestBoardSettingsEndpoints.HandleLocaleGetAsync(getContext, logger);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            using var doc = ReadResponseJson(getContext);
            var root = doc.RootElement;
            Assert.True(root.GetProperty("ok").GetBoolean());
            Assert.Equal("en", root.GetProperty("currentLocaleCode").GetString());
            Assert.Equal(["en"], root.GetProperty("availableLocaleCodes").EnumerateArray().Select(x => x.GetString()!).ToArray());
            Assert.Equal(["en"], root.GetProperty("enabledLocaleCodes").EnumerateArray().Select(x => x.GetString()!).ToArray());
            var language = Assert.Single(root.GetProperty("languages").EnumerateArray());
            Assert.Equal("en", language.GetProperty("code").GetString());
            Assert.Equal("English", language.GetProperty("name").GetString());
        }
        finally
        {
            DeleteDirectoryIfExists(tempDirectory);
        }
    }

    private static LocaleTestStack CreateLocaleStack(
        Dictionary<string, Dictionary<string, string>> localesByCode,
        Dictionary<string, string> languages,
        string initialLocale,
        string settingsDirectory)
    {
        Directory.CreateDirectory(settingsDirectory);
        var logger = CreateNoopLogger();
        var localeServiceLogger = DispatchProxy.Create<ISptLogger<LocaleService>, NoopLoggerProxy>();

        var global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, entries) in localesByCode)
        {
            var dict = new GlobalLocaleDictionary();
            foreach (var (k, v) in entries)
            {
                dict[k] = v;
            }

            global[code] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true);
        }

        var localeTable = new LocaleTable
        {
            Global = global,
            Menu = [],
            Languages = languages
        };
        var localeConfig = new LocaleConfig
        {
            GameLocale = initialLocale,
            ServerLocale = initialLocale,
            ServerSupportedLocales = [.. localesByCode.Keys],
            Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };
        var localeService = new LocaleService(localeServiceLogger, localeTable, localeConfig);
        var discovery = new SptGlobalLocaleDiscovery(localeTable);
        var settingsStore = new LocaleSettingsStore(
            logger,
            discovery,
            () => initialLocale,
            IOPath.Combine(settingsDirectory, "locale.json"));
        var localeCatalog = new SptLocaleCatalog(logger, localeService, settingsStore);

        var templates = CreateEmptyTemplateTable();
        var itemCatalog = new SptItemTemplateCatalog(templates);
        var traders = new TradersTable();
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var questLocale = new QuestLocaleTextResolver(localeCatalog);
        var displayNameResolver = new SptDisplayNameResolver(
            localeCatalog,
            questLocale,
            new ItemDisplayNameResolver(localeCatalog, itemCatalog),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback),
            new LocaleDiagnosticsService(localeCatalog, questLocale));

        return new LocaleTestStack(
            logger,
            discovery,
            settingsStore,
            localeCatalog,
            templates,
            traders,
            displayNameResolver);
    }

    private static QuestIndexBuilder CreateQuestIndexBuilderForMapFinalizer(LocaleTestStack stack)
    {
        var mapLocale = new MapLocaleResolver(stack.LocaleCatalog);
        var tables = new ObjectiveMapTables(
            QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto()),
            SptLocationMapSignalCatalog.CreateForTests(),
            mapLocale);
        var assigner = new ObjectiveMapAssigner(tables, mapLocale);

        return new QuestIndexBuilder(
            jsonUtil: null!,
            profileSelection: null!,
            questVisibility: null!,
            seasonalVisibility: null!,
            questConfig: null!,
            objectiveMapAssigner: assigner,
            eventQuestCatalogFile: null!,
            mapLocale: mapLocale,
            traderLocale: new TraderLocaleResolver(stack.LocaleCatalog),
            questAssortUnlockIndex: null!,
            questServiceUnlockIndex: null!,
            hideoutLocale: new HideoutLocaleResolver(stack.LocaleCatalog),
            questProductionUnlockIndex: null!,
            questSourceReader: null!,
            rewardExtractor: null!,
            logger: stack.Logger,
            displayNameResolver: stack.DisplayNameResolver);
    }

    private static QuestIndexObjectiveLeafDto CreateKillsLeaf(string conditionId)
        => new(
            ObjectiveId: $"q:{conditionId}",
            ConditionId: conditionId,
            ConditionGuid: null,
            MissingConditionGuid: false,
            ConditionType: "Kills",
            Depth: 0,
            Path: "root[0]",
            Target: "Savage");

    private static TemplateTable CreateEmptyTemplateTable()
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

    private static DefaultHttpContext CreateGetContext(IServiceProvider services)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    private static string CreateTempDirectory(string prefix)
    {
        var path = IOPath.Combine(IOPath.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectoryIfExists(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private static ISptLogger<NyxsQuestTrackerMod> CreateNoopLogger()
        => DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, NoopLoggerProxy>();

    private sealed record LocaleTestStack(
        ISptLogger<NyxsQuestTrackerMod> Logger,
        SptGlobalLocaleDiscovery Discovery,
        LocaleSettingsStore SettingsStore,
        SptLocaleCatalog LocaleCatalog,
        TemplateTable Templates,
        TradersTable Traders,
        SptDisplayNameResolver DisplayNameResolver);

#pragma warning disable CA1852
    private class NoopLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }
#pragma warning restore CA1852
}
