using System;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services.Server;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class SptSeasonalEventVisibilityResolver
{
    private readonly Func<SptSeasonalState> _stateReader;

    public SptSeasonalEventVisibilityResolver(
        SeasonalEventService seasonalEventService,
        SptQuestConfigProvider questConfigProvider)
        : this(() => ReadFromSpt(seasonalEventService, questConfigProvider))
    {
    }

    internal SptSeasonalEventVisibilityResolver(Func<SptSeasonalState> stateReader)
    {
        ArgumentNullException.ThrowIfNull(stateReader);
        _stateReader = stateReader;
    }

    public SptSeasonalState GetSptSeasonalState() => _stateReader();

    public EffectiveQuestVisibilitySnapshot Resolve(QuestVisibilityStore.QuestVisibilitySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Resolve(settings, _stateReader());
    }

    public static EffectiveQuestVisibilitySnapshot Resolve(
        QuestVisibilityStore.QuestVisibilitySettingsDto settings,
        SptSeasonalState sptState)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(sptState);

        var normalizedSettings = new QuestVisibilityStore.QuestVisibilitySettingsDto(
            schemaVersion: QuestBoardVersions.Schemas.QuestVisibility,
            christmasMode: settings.ChristmasMode,
            halloweenMode: settings.HalloweenMode,
            mortarStrikesMode: settings.MortarStrikesMode,
            otherEventsMode: settings.OtherEventsMode,
            showArenaQuests: settings.ShowArenaQuests);

        var effective = new ResolvedQuestVisibility(
            Christmas: ResolveMode(normalizedSettings.ChristmasMode, sptState.ChristmasActive),
            Halloween: ResolveMode(normalizedSettings.HalloweenMode, sptState.HalloweenActive),
            MortarStrikes: ResolveMode(normalizedSettings.MortarStrikesMode, sptState.ShowNonSeasonalEventQuests),
            OtherEvents: ResolveMode(normalizedSettings.OtherEventsMode, sptState.ShowNonSeasonalEventQuests),
            Arena: normalizedSettings.ShowArenaQuests);

        return new EffectiveQuestVisibilitySnapshot(normalizedSettings, effective, sptState);
    }

    public static ResolvedQuestVisibility ResolveWithoutSpt(QuestVisibilityStore.QuestVisibilitySettingsDto settings)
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
        SptQuestConfigProvider? questConfigProvider)
    {
        var automaticDetectionEnabled = SafeRead(() => seasonalEventService?.IsAutomaticEventDetectionEnabled() ?? false);
        var christmasActive = SafeRead(() => seasonalEventService?.ChristmasEventEnabled() ?? false);
        var halloweenActive = SafeRead(() => seasonalEventService?.HalloweenEventEnabled() ?? false);
        var showNonSeasonalEventQuests = SafeRead(() => questConfigProvider?.GetOrLoad()?.ShowNonSeasonalEventQuests ?? false);

        return new SptSeasonalState(
            AutomaticDetectionEnabled: automaticDetectionEnabled,
            ChristmasActive: christmasActive,
            HalloweenActive: halloweenActive,
            ShowNonSeasonalEventQuests: showNonSeasonalEventQuests);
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
    bool ShowNonSeasonalEventQuests);

public sealed record ResolvedQuestVisibility(
    bool Christmas,
    bool Halloween,
    bool MortarStrikes,
    bool OtherEvents,
    bool Arena);

public sealed record EffectiveQuestVisibilitySnapshot(
    QuestVisibilityStore.QuestVisibilitySettingsDto Configured,
    ResolvedQuestVisibility Effective,
    SptSeasonalState SptState);
