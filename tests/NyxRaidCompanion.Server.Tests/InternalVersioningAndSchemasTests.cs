using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class InternalVersioningAndSchemasTests
{
    [Fact]
    public void StoresLoadLegacyFilesWithoutSchemaVersionAndSerializeSchemaVersion1()
    {
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-schema-compat-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

            // 1. Legacy locale.json without schemaVersion (PascalCase on disk)
            var localePath = IOPath.Combine(tempDir, "locale.json");
            File.WriteAllText(localePath, """{"LocaleCode":"fr"}""");
            var localeStore = new LocaleSettingsStore(logger, discovery: null, desiredLocaleProvider: null, filePath: localePath);
            var loadedLocale = localeStore.Get();
            Assert.Equal("fr", loadedLocale.LocaleCode);
            Assert.Equal(RaidBoardVersions.Schemas.Locale, loadedLocale.SchemaVersion);

            localeStore.Save(new LocaleSettingsStore.LocaleSettingsDto("de"));
            using (var doc = JsonDocument.Parse(File.ReadAllText(localePath)))
            {
                Assert.Equal(RaidBoardVersions.Schemas.Locale, doc.RootElement.GetProperty("schemaVersion").GetInt32());
                Assert.Equal("de", doc.RootElement.GetProperty("LocaleCode").GetString());
            }

            // 2. Legacy profile-selection.json without schemaVersion (PascalCase on disk)
            var profilePath = IOPath.Combine(tempDir, "profile-selection.json");
            File.WriteAllText(profilePath, """{"ProfileId":"111111111111111111111111"}""");
            var profileStore = new SelectedProfileStore(logger, profilePath);
            Assert.Equal("111111111111111111111111", profileStore.TryGetSelectedProfileId());

            profileStore.SaveSelectedProfileId("222222222222222222222222");
            using (var doc = JsonDocument.Parse(File.ReadAllText(profilePath)))
            {
                Assert.Equal(RaidBoardVersions.Schemas.ProfileSelection, doc.RootElement.GetProperty("schemaVersion").GetInt32());
                Assert.Equal("222222222222222222222222", doc.RootElement.GetProperty("ProfileId").GetString());
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void QuestMapOverrideCatalogWarnsOnUnsupportedFutureVersionWhileLoadingBestEffort()
    {
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-map-override-ver-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var overridesPath = IOPath.Combine(tempDir, "quest-map-overrides.json");
            File.WriteAllText(
                overridesPath,
                """
                {
                  "version": 99,
                  "scopedOverrides": {
                    "q1:c1": ["bigmap"]
                  },
                  "tokenOverrides": {
                    "zone_x": ["woods"]
                  }
                }
                """);

            var logger = CapturingWarningLoggerProxy.Create(out var warnings);
            var catalog = new QuestMapOverrideCatalog(logger, overridesPath);

            Assert.True(catalog.TryResolveScoped("q1", "c1", out var scopedMaps));
            Assert.Equal(["bigmap"], scopedMaps);
            Assert.True(catalog.TryResolveToken("zone_x", out var tokenMaps));
            Assert.Equal(["woods"], tokenMaps);

            var warning = Assert.Single(warnings);
            Assert.Contains("99", warning, StringComparison.Ordinal);
            Assert.Contains(
                RaidBoardVersions.Schemas.QuestMapOverrides.ToString(System.Globalization.CultureInfo.InvariantCulture),
                warning,
                StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void AllSnapshotProvidersAndIndexBuildersEmitUnifiedApiVersion100()
    {
        var tempDir = IOPath.Combine(IOPath.GetTempPath(), $"nqt-unified-api-ver-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = new JsonUtil([new SptJsonConverterRegistrator()]);
            var templates = CreateEmptyTemplateTable();
            var traders = new TradersTable();
            var hideout = CreateEmptyHideoutTable();
            var localeTable = new LocaleTable
            {
                Global = [],
                Menu = [],
                Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
            };
            var localeSettings = new LocaleSettingsStore(logger, discovery: null, desiredLocaleProvider: null, filePath: IOPath.Combine(tempDir, "locale.json"));
            var localeCatalog = new SptLocaleCatalog(
                logger,
                new LocaleService(
                    TestLoggerFactory.Create<LocaleService>(),
                    localeTable,
                    new LocaleConfig
                    {
                        GameLocale = "en",
                        ServerLocale = "en",
                        ServerSupportedLocales = ["en"],
                        Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                    }),
                localeSettings);

            var itemCatalog = new SptItemTemplateCatalog(templates);
            var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
            var questLocale = new QuestLocaleTextResolver(localeCatalog);
            var traderCatalog = new SptTraderCatalog(traders);
            var displayNames = new SptDisplayNameResolver(
                localeCatalog,
                questLocale,
                new ItemDisplayNameResolver(localeCatalog, itemCatalog),
                new TraderDisplayNameResolver(traderCatalog),
                new CustomizationDisplayNameResolver(localeCatalog, fallback),
                new AchievementDisplayNameResolver(localeCatalog, fallback));
            var traderLocale = new TraderLocaleResolver(localeCatalog);
            var hideoutLocale = new HideoutLocaleResolver(localeCatalog);
            var mapLocale = new MapLocaleResolver(localeCatalog);
            var skillDisplayNames = new SkillDisplayNameResolver(displayNames);
            var rewardExtractor = new QuestIndexRewardExtractor(displayNames, traderLocale, hideoutLocale, skillDisplayNames);

            var questConfig = new QuestConfig
            {
                MailRedeemTimeHours = [],
                UsecOnlyQuests = [],
                BearOnlyQuests = [],
                ProfileBlacklist = [],
                ProfileWhitelist = [],
                WithheldQuests = [],
                HiddenVariableGates = [],
                RepeatableQuestTemplates = null!,
                ShowNonSeasonalEventQuests = false,
                EventQuests = [],
                RepeatableQuests = [],
                LocationIdMap = [],
            };

            var runtimeState = new QuestIndexRuntimeState();
            var assigner = new ObjectiveMapAssigner(
                new ObjectiveMapTables(
                    QuestMapOverrideCatalog.CreateForTests(new QuestMapOverrideFileDto()),
                    SptLocationMapSignalCatalog.CreateForTests(),
                    mapLocale),
                mapLocale);
            var hideoutProductionCatalog = new HideoutProductionCatalogFileService(hideout, jsonUtil);
            var productionUnlockIndex = new HideoutQuestProductionUnlockIndex(logger, hideoutProductionCatalog, hideoutLocale, displayNames);
            var indexBuilder = new QuestIndexBuilder(
                jsonUtil: jsonUtil,
                profileSelection: null!,
                questVisibility: new QuestVisibilityStore(logger, IOPath.Combine(tempDir, "quest-visibility.json")),
                seasonalVisibility: new SptSeasonalEventVisibilityResolver(static () => new SptSeasonalState(false, false, false, false)),
                questConfig: new SptQuestConfigProvider(questConfig),
                objectiveMapAssigner: assigner,
                eventQuestCatalogFile: new EventQuestCatalogFileService(logger, questConfig),
                mapLocale: mapLocale,
                traderLocale: traderLocale,
                questAssortUnlockIndex: null!,
                questServiceUnlockIndex: null!,
                hideoutLocale: hideoutLocale,
                questProductionUnlockIndex: productionUnlockIndex,
                questSourceReader: null!,
                rewardExtractor: rewardExtractor,
                logger: logger,
                displayNameResolver: displayNames);

            var treeBuilder = new QuestIndexTreeBuilder(
                rewardExtractor,
                new TraderQuestAssortUnlockIndex(traders, templates, static _ => "Trader", static id => id, static id => id),
                new TraderQuestServiceUnlockIndex(new TraderServiceCatalog(traders), static _ => "Trader", static (s, _) => s),
                productionUnlockIndex);
            var buildPipeline = new QuestIndexBuildPipeline(
                runtimeState,
                indexBuilder,
                treeBuilder,
                logger);
            var warmupService = new QuestIndexWarmupService(runtimeState, buildPipeline, logger);
            var indexProvider = new QuestIndexProvider(runtimeState, buildPipeline, warmupService);

            var indexDto = new QuestIndexResponseDto(
                ApiVersion: QuestIndexProvider.CurrentApiVersion,
                IndexVersion: QuestIndexBuilder.ComputeContentHash(RaidBoardVersions.ApiVersion, new QuestIndexStatsDto(0, 0, 0), []),
                GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
                BuildDurationMs: 37,
                Stats: new QuestIndexStatsDto(0, 0, 0),
                Quests: []);
            runtimeState.StoreSuccessfulBuild(
                indexDto,
                indexDto.IndexVersion,
                indexBuilder.GetCurrentFilterSignature());
            var treeDto = buildPipeline.GetOrBuildTree();
            Assert.Equal("1.0.0", indexDto.ApiVersion);
            Assert.Equal("1.0.0", treeDto.ApiVersion);
            Assert.Equal(indexDto.IndexVersion, treeDto.IndexVersion);
            Assert.True(treeDto.BuildDurationMs >= indexDto.BuildDurationMs);
            Assert.True(buildPipeline.TryPrewarmTree());
            Assert.Same(treeDto, indexProvider.GetOrBuildTree());
            Assert.False(new QuestIndexBuildPipeline(runtimeState, indexBuilder, null!, logger).TryPrewarmTree());

            var profileResolver = CreateEmptyProfileResolver(logger, IOPath.Combine(tempDir, "profile-selection.json"));
            var snapshotCache = new RaidBoardSnapshotCache();

            // /api/status
            var statusProvider = new ProfileQuestStatusSnapshotProvider(
                profileResolver,
                indexProvider,
                new QuestStatusVersionCache(),
                snapshotCache,
                jsonUtil,
                assigner,
                displayNames,
                traderLocale,
                rewardExtractor,
                mapLocale,
                logger);
            var statusVer = statusProvider.BuildStatusVersion();
            var statusUnchanged = statusProvider.BuildUnchangedStatus(statusVer);
            var statusFull = statusProvider.BuildStatusSnapshot();
            Assert.Equal("1.0.0", statusVer.ApiVersion);
            Assert.Equal("1.0.0", statusUnchanged.ApiVersion);
            Assert.Equal("1.0.0", statusFull.ApiVersion);

            // /api/items
            var hideoutCatalog = new HideoutCatalogFileService(hideout, jsonUtil);
            var itemsProvider = new ProfileRequiredItemInventorySnapshotProvider(
                profileResolver,
                indexProvider,
                new ProfileInventoryCounter(),
                hideoutCatalog,
                snapshotCache,
                itemCatalog,
                jsonUtil,
                displayNames);
            var itemsVer = itemsProvider.BuildVersion();
            var itemsUnchanged = ProfileRequiredItemInventorySnapshotProvider.BuildUnchanged(itemsVer);
            var itemsFull = itemsProvider.Build();
            Assert.Equal("1.0.0", itemsVer.ApiVersion);
            Assert.Equal("1.0.0", itemsUnchanged.ApiVersion);
            Assert.Equal("1.0.0", itemsFull.ApiVersion);

            // /api/hideout
            var hideoutProvider = new ProfileHideoutProgressSnapshotProvider(
                profileResolver,
                hideoutCatalog,
                hideoutLocale,
                displayNames,
                new FirInventoryCounter(),
                skillDisplayNames,
                snapshotCache);
            var hideoutVer = hideoutProvider.BuildVersion();
            var hideoutUnchanged = hideoutProvider.BuildUnchanged(hideoutVer);
            var hideoutFull = hideoutProvider.Build();
            Assert.Equal("1.0.0", hideoutVer.ApiVersion);
            Assert.Equal("1.0.0", hideoutUnchanged.ApiVersion);
            Assert.Equal("1.0.0", hideoutFull.ApiVersion);

            // /api/skills
            var skillsProvider = new ProfileSkillProgressSnapshotProvider(
                profileResolver,
                indexProvider,
                new QuestSkillRequirementCatalog(templates, jsonUtil),
                skillDisplayNames,
                snapshotCache);
            var skillsVer = skillsProvider.BuildVersion();
            var skillsUnchanged = skillsProvider.BuildUnchanged(skillsVer);
            var skillsFull = skillsProvider.Build();
            Assert.Equal("1.0.0", skillsVer.ApiVersion);
            Assert.Equal("1.0.0", skillsUnchanged.ApiVersion);
            Assert.Equal("1.0.0", skillsFull.ApiVersion);

            // /api/achievements
            var achievementCatalog = new SptAchievementCatalog(templates, jsonUtil, displayNames, rewardExtractor, mapLocale);
            var achievementsProvider = new ProfileAchievementProgressSnapshotProvider(
                profileResolver,
                achievementCatalog,
                new AchievementIconResolver(achievementCatalog, new ImageRouterService(), new FileUtil(), tempDir),
                displayNames,
                snapshotCache);
            var achVer = achievementsProvider.BuildVersion();
            var achUnchanged = achievementsProvider.BuildUnchanged(achVer);
            var achFull = achievementsProvider.Build();
            Assert.Equal("1.0.0", achVer.ApiVersion);
            Assert.Equal("1.0.0", achUnchanged.ApiVersion);
            Assert.Equal("1.0.0", achFull.ApiVersion);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static SelectedPmcProfileResolver CreateEmptyProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
        string selectionPath)
    {
        var saveServer = new SaveServer(
            fileUtil: null!,
            saveLoadRouters: [],
            jsonUtil: null!,
            hashUtil: null!,
            profileValidatorService: null!,
            backupService: null!,
            logger: TestLoggerFactory.Create<SaveServer>(),
            coreConfig: null!);
        var profileHelper = new ProfileHelper(
            logger: TestLoggerFactory.Create<ProfileHelper>(),
            templateTable: null!,
            globalTable: null!,
            cloner: null!,
            saveServer: saveServer,
            watermark: null!,
            timeUtil: new TimeUtil(),
            serverLocalisationService: null!,
            inventoryConfig: null!);

        return new SelectedPmcProfileResolver(
            new ProfileSelectionService(
                profileHelper,
                new ActiveProfileTracker(profileActivityService: null!),
                new SelectedProfileStore(logger, selectionPath)));
    }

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
            LeagueRanks = [],
        };

    internal static HideoutTable CreateEmptyHideoutTable()
        => new()
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData
            {
                Recipes = [],
                ScavRecipes = [],
                CultistRecipes = [],
            },
            Settings = null!,
            Qte = [],
        };

#pragma warning disable CA1852 // DispatchProxy requires an unsealed proxy base type.
    private class CapturingWarningLoggerProxy : DispatchProxy
    {
        private readonly List<string> _warnings = [];

        public static ISptLogger<NyxRaidCompanionMod> Create(out List<string> warnings)
        {
            var logger = DispatchProxy.Create<ISptLogger<NyxRaidCompanionMod>, CapturingWarningLoggerProxy>();
            var proxy = (CapturingWarningLoggerProxy)(object)logger;
            warnings = proxy._warnings;
            return logger;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "Warning" && args is { Length: > 0 } && args[0] is string message)
            {
                _warnings.Add(message);
            }

            return targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
        }
    }
#pragma warning restore CA1852
}
