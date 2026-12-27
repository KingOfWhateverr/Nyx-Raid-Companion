using System;
using System.Collections.Generic;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class SptTestFixtures
{
    // SPT registers converters in static options during JsonUtil construction.
    private static readonly Lazy<JsonUtil> s_json = new(() => new JsonUtil([new SptJsonConverterRegistrator()]));

    internal static JsonUtil CreateJsonUtil() => s_json.Value;

    internal static EventTaskCatalogFileService CreateEventTaskCatalogFileService(
        ISptLogger<NyxRaidCompanionMod> logger, QuestConfig config, string tempDirectory)
        => new(logger, new SptTaskConfigProvider(config), IOPath.Combine(tempDirectory, "event-tasks.json"));

    internal static TemplateTable CreateEmptyTemplateTable(
        List<Achievement>? achievements = null,
        HandbookBase? handbook = null)
        => new()
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = handbook ?? null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = achievements ?? [],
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

    internal static QuestConfig CreateEmptyQuestConfig()
        => new()
        {
            WithheldQuests = [],
            HiddenVariableGates = [],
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
        };

    internal static HideoutTable CreateHideoutTable(HideoutSettingsBase? settings = null)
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
            Settings = settings ?? null!,
            Qte = [],
        };

    internal static SelectedPmcProfileResolver CreateProfileResolver(
        ISptLogger<NyxRaidCompanionMod> logger,
        string selectionPath,
        params SptProfile[] profiles)
        => CreateProfileResolver(out _, logger, selectionPath, profiles);

    internal static SelectedPmcProfileResolver CreateProfileResolver(
        out SaveServer saveServer,
        ISptLogger<NyxRaidCompanionMod> logger,
        string selectionPath,
        params SptProfile[] profiles)
    {
        saveServer = new SaveServer(
            fileUtil: null!,
            saveLoadRouters: [],
            jsonUtil: null!,
            hashUtil: null!,
            profileValidatorService: null!,
            backupService: null!,
            logger: TestLoggerFactory.Create<SaveServer>(),
            coreConfig: null!);
        foreach (var profile in profiles)
        {
            saveServer.AddProfile(profile);
        }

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
                new ActiveProfileTracker(new ProfileActivityService(new TimeUtil(), saveServer)),
                new SelectedProfileStore(logger, selectionPath)));
    }
}
