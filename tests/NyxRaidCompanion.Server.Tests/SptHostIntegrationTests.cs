using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.DI;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Services.Server;
using SPTarkov.Server.Core.Utils;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptHostIntegrationTests
{
    private const string FirstProfileId = "111111111111111111111111";
    private const string SecondProfileId = "222222222222222222222222";

    [Fact]
    public async Task SptContainerResolvesAllModServicesAndControllersInARequestScope()
    {
        var assembly = typeof(NyxRaidCompanionMod).Assembly;
        var types = assembly.GetTypes().Where(t => t.IsClass && !t.IsAbstract).ToArray();
        var injectables = types.Where(t => t.IsDefined(typeof(Injectable))).ToArray();
        var controllers = types.Where(t => typeof(ControllerBase).IsAssignableFrom(t)).ToArray();
        Assert.True(injectables.Length >= 76);
        Assert.Equal(6, controllers.Length);

        // RequestServices lookups are invisible to constructor validation.
        Type[] endpointServices =
        [
            typeof(Achievements.AchievementIconResolver),
            typeof(Achievements.ProfileAchievementProgressSnapshotProvider),
            typeof(Achievements.SptAchievementCatalog),
            typeof(Hideout.HideoutCatalogFileService),
            typeof(Hideout.HideoutProductionCatalogFileService),
            typeof(Hideout.HideoutTaskProductionUnlockIndex),
            typeof(Hideout.ProfileHideoutProgressSnapshotProvider),
            typeof(Indexing.TaskIndexProvider),
            typeof(Items.ProfileRequiredItemInventorySnapshotProvider),
            typeof(Items.TaskKeyCatalog),
            typeof(Localization.HandbookAssetAndPriceCatalog),
            typeof(Localization.MapLocaleResolver),
            typeof(Localization.SptDisplayNameResolver),
            typeof(Localization.SptGlobalLocaleDiscovery),
            typeof(Localization.SptItemTemplateCatalog),
            typeof(Localization.SptLocaleCatalog),
            typeof(Localization.TaskImageResolver),
            typeof(Localization.TraderAvatarResolver),
            typeof(Localization.TraderLocaleResolver),
            typeof(Maps.SptLocationMapSignalCatalog),
            typeof(Maps.SptMapBossCatalog),
            typeof(Maps.SptMapExfilCatalog),
            typeof(Maps.TaskMapOverrideCatalog),
            typeof(Prestige.PrestigeIconResolver),
            typeof(Skills.ProfileSkillProgressSnapshotProvider),
            typeof(Skills.TaskSkillRequirementCatalog),
            typeof(Status.EventTaskCatalogFileService),
            typeof(Status.LocaleSettingsStore),
            typeof(Status.PinnedTasksStore),
            typeof(Status.ProfileCatalogProvider),
            typeof(Status.ProfileTaskStatusSnapshotProvider),
            typeof(Status.RaidBoardSnapshotCache),
            typeof(Status.SptProgressionMetadataProvider),
            typeof(Status.SptSeasonalEventVisibilityResolver),
            typeof(Status.TaskNotesStore),
            typeof(Status.TaskVisibilityStore),
            typeof(Story.ProfileStoryStatusSnapshotProvider),
            typeof(Story.StoryAdvisoriesCatalog),
            typeof(Story.StoryIndexProvider),
            typeof(Traders.SptTraderAssortOfferCatalog),
            typeof(Traders.TraderTaskAssortUnlockIndex),
            typeof(Traders.TraderTaskServiceUnlockIndex),
            typeof(Util.SelectedPmcProfileResolver),
        ];
        Assert.All(endpointServices, type => Assert.Contains(type, injectables));

        var services = new ServiceCollection();
        services.AddSingleton(TestLoggerFactory.Create<NyxRaidCompanionMod>());
        Type[] hostServices =
        [
            typeof(ProfileHelper), typeof(QuestHelper), typeof(HttpConfig), typeof(QuestConfig),
            typeof(TraderConfig), typeof(WeatherConfig), typeof(GlobalTable), typeof(HideoutTable),
            typeof(LocaleTable), typeof(LocationTable), typeof(TemplateTable), typeof(TradersTable),
            typeof(SaveServer), typeof(FenceService), typeof(ImageRouterService), typeof(LocaleService),
            typeof(ProfileActivityService), typeof(SeasonalEventService), typeof(FileUtil), typeof(JsonUtil)
        ];
        foreach (var type in hostServices)
        {
            services.AddSingleton(type, RuntimeHelpers.GetUninitializedObject(type));
        }

        var handler = new DependencyInjectionHandler(services);
        handler.AddInjectableTypesFromAssembly(assembly);
        handler.InjectAll();
        foreach (var controller in controllers)
        {
            services.AddScoped(controller);
        }

        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        await using var scope = provider.CreateAsyncScope();
        Assert.All(injectables.Concat(controllers), type =>
            Assert.IsType(type, scope.ServiceProvider.GetRequiredService(type)));
    }

    [Fact]
    public void TaskIndexWarmupUsesThePostLoadLifecycle()
    {
        Assert.True(typeof(IOnLoad).IsAssignableFrom(typeof(TaskIndexProvider)));

        var injectable = typeof(TaskIndexProvider).GetCustomAttribute<Injectable>();
        Assert.NotNull(injectable);
        Assert.Equal(OnLoadOrder.PostLoad + 100_000, injectable.TypePriority);
    }

    [Fact]
    public void ActiveProfileTrackerReturnsNullWithoutRecentActivity()
    {
        var tracker = CreateTracker(out _);

        Assert.Null(tracker.TryGetActiveProfileId());
    }

    [Fact]
    public void ActiveProfileTrackerUsesSptActivityAndPreferredProfile()
    {
        var tracker = CreateTracker(out var activity, out var timeUtil);
        var timestamp = timeUtil.GetTimeStamp();
        activity.AddActiveProfile(new MongoId(FirstProfileId), timestamp);
        activity.AddActiveProfile(new MongoId(SecondProfileId), timestamp);

        Assert.Equal(SecondProfileId, tracker.TryGetActiveProfileId(SecondProfileId));
    }

    [Fact]
    public void ActiveProfileSelectionKeepsAStillActiveStickyChoice()
    {
        var active = new[] { SecondProfileId, FirstProfileId };

        var selected = ActiveProfileTracker.SelectActiveProfileId(
            active,
            preferredProfileId: null,
            previousProfileId: SecondProfileId);

        Assert.Equal(SecondProfileId, selected);
    }

    [Fact]
    public void ActiveProfileSelectionMovesWhenTheStickyChoiceDisappears()
    {
        var selected = ActiveProfileTracker.SelectActiveProfileId(
            new[] { FirstProfileId },
            preferredProfileId: null,
            previousProfileId: SecondProfileId);

        Assert.Equal(FirstProfileId, selected);
    }

    [Fact]
    public void ActiveProfileSelectionKeepsManualPreferenceOnlyWhileItRemainsActive()
    {
        var overlappingSelection = ActiveProfileTracker.SelectActiveProfileId(
            new[] { FirstProfileId, SecondProfileId },
            preferredProfileId: FirstProfileId,
            previousProfileId: FirstProfileId);

        var selectionAfterOldProfileExpires = ActiveProfileTracker.SelectActiveProfileId(
            new[] { SecondProfileId },
            preferredProfileId: FirstProfileId,
            previousProfileId: overlappingSelection);

        Assert.Equal(FirstProfileId, overlappingSelection);
        Assert.Equal(SecondProfileId, selectionAfterOldProfileExpires);
    }

    private static ActiveProfileTracker CreateTracker(out ProfileActivityService activity)
        => CreateTracker(out activity, out _);

    private static ActiveProfileTracker CreateTracker(
        out ProfileActivityService activity,
        out TimeUtil timeUtil)
    {
        timeUtil = new TimeUtil();
        activity = new ProfileActivityService(timeUtil, null!);
        return new ActiveProfileTracker(activity);
    }
}
