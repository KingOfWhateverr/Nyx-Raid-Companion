using System;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services.Server;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class SptSeasonalEventVisibilityResolver
{
    private readonly Func<SptSeasonalState> _stateReader;

    public SptSeasonalEventVisibilityResolver(
        SeasonalEventService seasonalEventService,
        SptTaskConfigProvider taskConfigProvider)
        : this(() => ReadFromSpt(seasonalEventService, taskConfigProvider))
    {
    }

    internal SptSeasonalEventVisibilityResolver(Func<SptSeasonalState> stateReader)
    {
        ArgumentNullException.ThrowIfNull(stateReader);
        _stateReader = stateReader;
    }

    public EffectiveTaskVisibilitySnapshot Resolve(TaskVisibilityStore.TaskVisibilitySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Resolve(settings, _stateReader());
    }

    public static EffectiveTaskVisibilitySnapshot Resolve(
        TaskVisibilityStore.TaskVisibilitySettingsDto settings,
        SptSeasonalState sptState)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(sptState);

        var normalizedSettings = new TaskVisibilityStore.TaskVisibilitySettingsDto(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: settings.ChristmasMode,
            halloweenMode: settings.HalloweenMode,
            mortarStrikesMode: settings.MortarStrikesMode,
            otherEventsMode: settings.OtherEventsMode,
            showArenaTasks: settings.ShowArenaTasks);

        var effective = new ResolvedTaskVisibility(
            Christmas: ResolveMode(normalizedSettings.ChristmasMode, sptState.ChristmasActive),
            Halloween: ResolveMode(normalizedSettings.HalloweenMode, sptState.HalloweenActive),
            MortarStrikes: ResolveMode(normalizedSettings.MortarStrikesMode, sptState.ShowNonSeasonalEventTasks),
            OtherEvents: ResolveMode(normalizedSettings.OtherEventsMode, sptState.ShowNonSeasonalEventTasks),
            Arena: normalizedSettings.ShowArenaTasks);

        return new EffectiveTaskVisibilitySnapshot(normalizedSettings, effective, sptState);
    }

    public static ResolvedTaskVisibility ResolveWithoutSpt(TaskVisibilityStore.TaskVisibilitySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Resolve(settings, new SptSeasonalState(false, false, false, false)).Effective;
    }

    private static bool ResolveMode(string mode, bool sptAutoActive)
        => EventVisibilityModes.Normalize(mode) switch
        {
            EventVisibilityModes.Show => true,
            EventVisibilityModes.Hide => false,
            _ => sptAutoActive,
        };

    private static SptSeasonalState ReadFromSpt(
        SeasonalEventService? seasonalEventService,
        SptTaskConfigProvider? taskConfigProvider)
    {
        var automaticDetectionEnabled = SafeRead(() => seasonalEventService?.IsAutomaticEventDetectionEnabled() ?? false);
        var christmasActive = SafeRead(() => seasonalEventService?.ChristmasEventEnabled() ?? false);
        var halloweenActive = SafeRead(() => seasonalEventService?.HalloweenEventEnabled() ?? false);
        var showNonSeasonalEventTasks = SafeRead(() => taskConfigProvider?.GetOrLoad()?.ShowNonSeasonalEventTasks ?? false);

        return new SptSeasonalState(
            AutomaticDetectionEnabled: automaticDetectionEnabled,
            ChristmasActive: christmasActive,
            HalloweenActive: halloweenActive,
            ShowNonSeasonalEventTasks: showNonSeasonalEventTasks);
    }

    private static bool SafeRead(Func<bool> reader)
    {
        try
        {
            return reader();
        }
        catch
        {
            // Seasonal cache or config may not be hydrated during early startup or isolated tests.
            return false;
        }
    }
}

public sealed record SptSeasonalState(
    bool AutomaticDetectionEnabled,
    bool ChristmasActive,
    bool HalloweenActive,
    bool ShowNonSeasonalEventTasks);

public sealed record ResolvedTaskVisibility(
    bool Christmas,
    bool Halloween,
    bool MortarStrikes,
    bool OtherEvents,
    bool Arena);

public sealed record EffectiveTaskVisibilitySnapshot(
    TaskVisibilityStore.TaskVisibilitySettingsDto Configured,
    ResolvedTaskVisibility Effective,
    SptSeasonalState SptState);
