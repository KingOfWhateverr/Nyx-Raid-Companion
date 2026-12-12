using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Achievements;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using NyxsQuestTracker.Server.Util;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardSettingsEndpoints
{
    internal static async Task HandleQuestVisibilityGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
            var seasonalResolver = context.RequestServices.GetRequiredService<SptSeasonalEventVisibilityResolver>();
            var snapshot = seasonalResolver.Resolve(store.Get());

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(BuildVisibilityGetPayload(snapshot));
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "quest-visibility GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_get_failed" });
        }
    }

    internal static async Task HandleQuestVisibilityPostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
            var seasonalResolver = context.RequestServices.GetRequiredService<SptSeasonalEventVisibilityResolver>();
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var doc = bodyRead.Document!;
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" });
                return;
            }

            var current = store.Get();

            if (!TryReadVisibilityMode(root, "christmasMode", "showChristmasEventQuests", current.ChristmasMode, out var christmasMode)
                || !TryReadVisibilityMode(root, "halloweenMode", "showHalloweenEventQuests", current.HalloweenMode, out var halloweenMode)
                || !TryReadVisibilityMode(root, "mortarStrikesMode", "showMortarStrikesEventQuests", current.MortarStrikesMode, out var mortarStrikesMode)
                || !TryReadVisibilityMode(root, "otherEventsMode", "showAllEventQuests", current.OtherEventsMode, out var otherEventsMode))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_visibility_mode" });
                return;
            }

            var updated = new QuestVisibilityStore.QuestVisibilitySettingsDto(
                schemaVersion: QuestBoardVersions.Schemas.QuestVisibility,
                christmasMode: christmasMode,
                halloweenMode: halloweenMode,
                mortarStrikesMode: mortarStrikesMode,
                otherEventsMode: otherEventsMode,
                showArenaQuests: ReadBool(root, "showArenaQuests", current.ShowArenaQuests));

            store.Save(updated);

            var snapshot = seasonalResolver.Resolve(updated);
            var kicked = provider.TryKickoffRebuildAsync("settings.quest_visibility");
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(BuildVisibilityPostPayload(snapshot, kicked));
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "quest-visibility POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_post_failed" });
        }
    }

    internal static async Task HandleLocaleGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
            var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();

            var languages = discovery.DiscoverLanguages();
            if (languages.Count == 0)
            {
                languages = [("en", "English")];
            }

            var available = languages.Select(x => x.Code).ToList();
            var enabled = available.ToList();

            var storedCode = store.Get().LocaleCode;
            var current = discovery.TryResolveSupportedLocaleCode(storedCode, out var canonical)
                ? canonical
                : (available.FirstOrDefault(code => string.Equals(code, "en", StringComparison.OrdinalIgnoreCase)) ?? available[0]);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                currentLocaleCode = current,
                availableLocaleCodes = available,
                enabledLocaleCodes = enabled,
                languages = languages.Select(x => new { code = x.Code, name = x.Name }).ToArray()
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "locale GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_get_failed" });
        }
    }

    internal static async Task HandleLocalePostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
            var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();
            var localeCatalog = context.RequestServices.GetRequiredService<SptLocaleCatalog>();
            var assortUnlockIndex = context.RequestServices.GetRequiredService<TraderQuestAssortUnlockIndex>();
            var serviceUnlockIndex = context.RequestServices.GetRequiredService<TraderQuestServiceUnlockIndex>();
            var hideoutProductionUnlockIndex = context.RequestServices.GetRequiredService<HideoutQuestProductionUnlockIndex>();
            var snapshotCache = context.RequestServices.GetRequiredService<QuestBoardSnapshotCache>();
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var doc = bodyRead.Document!;
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" });
                return;
            }

            var requested = ReadString(root, "localeCode", string.Empty);
            if (!discovery.TryResolveSupportedLocaleCode(requested, out var applied))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "unsupported_locale" });
                return;
            }

            store.Save(new LocaleSettingsStore.LocaleSettingsDto(LocaleCode: applied));
            localeCatalog.Refresh();
            assortUnlockIndex.Invalidate();
            serviceUnlockIndex.Invalidate();
            hideoutProductionUnlockIndex.Invalidate();
            context.RequestServices.GetService<SptTraderAssortOfferCatalog>()?.Invalidate();
            context.RequestServices.GetService<SptAchievementCatalog>()?.Invalidate();
            snapshotCache.Clear();

            var kicked = provider.TryKickoffRebuildAsync("settings.locale");
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, localeCode = applied, kicked });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "locale POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_post_failed" });
        }
    }

    internal static async Task HandleProfilePostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var doc = bodyRead.Document!;
            var root = doc.RootElement;
            var profileId = ReadString(root, "profileId", string.Empty);

            var resolver = context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>();
            if (!resolver.SetSelectedProfileId(profileId, out var resolved))
            {
                context.Response.StatusCode = 404;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "profile_not_found" });
                return;
            }

            var info = ProfileValueReader.GetObject(resolved.PmcData, "Info");

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profile = new
                {
                    profileId = resolved.ProfileId,
                    nickname = ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
                    side = ProfileValueReader.GetString(info, "Side") ?? string.Empty,
                    level = ProfileValueReader.GetInt(info, "Level")
                }
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "profile POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "profile_post_failed" });
        }
    }

    internal static async Task HandlePinsGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<PinnedQuestsStore>();
            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            var profileId = !string.IsNullOrWhiteSpace(requestedProfileId)
                ? requestedProfileId.Trim()
                : context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>().Resolve(null).ProfileId;

            var pinnedQuestIds = store.GetPinnedQuestIds(profileId);
            var pinnedHideoutTargets = store.GetPinnedHideoutTargets(profileId);
            var pinnedCraftIds = store.GetPinnedCraftIds(profileId);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId = profileId ?? string.Empty,
                pinnedQuestIds,
                pinnedHideoutTargets,
                pinnedCraftIds,
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "pins GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "pins_get_failed" });
        }
    }

    internal static async Task HandlePinsPostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<PinnedQuestsStore>();

            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var root = bodyRead.Document!.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" });
                return;
            }

            if (!TryParseStringArray(root, "pinnedQuestIds", out var hasQuestIds, out var parsedQuestIds))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_quest_ids" });
                return;
            }

            if (!TryParseStringArray(root, "pinnedHideoutTargets", out var hasHideoutTargets, out var parsedHideoutTargets))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_hideout_targets" });
                return;
            }

            if (!TryParseStringArray(root, "pinnedCraftIds", out var hasCraftIds, out var parsedCraftIds))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_craft_ids" });
                return;
            }

            if (!hasQuestIds && !hasHideoutTargets && !hasCraftIds)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_quest_ids" });
                return;
            }

            var requestedProfileId = ReadString(root, "profileId", string.Empty);
            var profileId = !string.IsNullOrWhiteSpace(requestedProfileId)
                ? requestedProfileId.Trim()
                : context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>().Resolve(null).ProfileId;

            if (string.IsNullOrWhiteSpace(profileId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "no_profile_selected" });
                return;
            }

            var (savedQuestIds, savedHideoutTargets, savedCraftIds) = store.SetPins(
                profileId,
                updateQuests: hasQuestIds,
                questIds: parsedQuestIds,
                updateHideout: hasHideoutTargets,
                hideoutTargets: parsedHideoutTargets,
                updateCrafts: hasCraftIds,
                craftIds: parsedCraftIds);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId,
                pinnedQuestIds = savedQuestIds,
                pinnedHideoutTargets = savedHideoutTargets,
                pinnedCraftIds = savedCraftIds,
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "pins POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "pins_post_failed" });
        }
    }

    internal static async Task HandleNotesGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestNotesStore>();
            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            var profileId = !string.IsNullOrWhiteSpace(requestedProfileId)
                ? requestedProfileId.Trim()
                : context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>().Resolve(null).ProfileId;

            var notes = store.GetNotes(profileId);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId = profileId ?? string.Empty,
                notes,
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "notes GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "notes_get_failed" });
        }
    }

    internal static async Task HandleNotesPostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestNotesStore>();

            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var root = bodyRead.Document!.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" });
                return;
            }

            var requestedProfileId = ReadString(root, "profileId", string.Empty);
            var profileId = !string.IsNullOrWhiteSpace(requestedProfileId)
                ? requestedProfileId.Trim()
                : context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>().Resolve(null).ProfileId;

            if (string.IsNullOrWhiteSpace(profileId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "no_profile_selected" });
                return;
            }

            if (TryGetPropertyIgnoreCase(root, "notes", out var notesProp))
            {
                if (notesProp.ValueKind != JsonValueKind.Object)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_notes_map" });
                    return;
                }

                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in notesProp.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.Null)
                    {
                        continue;
                    }

                    if (entry.Value.ValueKind != JsonValueKind.String)
                    {
                        context.Response.StatusCode = StatusCodes.Status400BadRequest;
                        context.Response.Headers["Cache-Control"] = "no-store";
                        await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_notes_map" });
                        return;
                    }

                    map[entry.Name] = entry.Value.GetString() ?? string.Empty;
                }

                var replaced = store.ReplaceNotes(profileId, map);
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    profileId,
                    notes = replaced,
                });
                return;
            }

            var questId = ReadString(root, "questId", string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(questId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_quest_id" });
                return;
            }

            string? note = null;
            if (TryGetPropertyIgnoreCase(root, "note", out var noteProp))
            {
                if (noteProp.ValueKind == JsonValueKind.String)
                {
                    note = noteProp.GetString();
                }
                else if (noteProp.ValueKind != JsonValueKind.Null)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_note" });
                    return;
                }
            }

            var updated = store.SetNote(profileId, questId, note);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId,
                notes = updated,
            });
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "notes POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "notes_post_failed" });
        }
    }

    private static object BuildVisibilityGetPayload(EffectiveQuestVisibilitySnapshot snapshot) => new
    {
        christmasMode = snapshot.Configured.ChristmasMode,
        halloweenMode = snapshot.Configured.HalloweenMode,
        mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
        otherEventsMode = snapshot.Configured.OtherEventsMode,
        showArenaQuests = snapshot.Configured.ShowArenaQuests,
        effective = BuildEffectiveVisibilityObject(snapshot.Effective),
        sptState = BuildSptStateObject(snapshot.SptState),
        showChristmasEventQuests = snapshot.Effective.Christmas,
        showHalloweenEventQuests = snapshot.Effective.Halloween,
        showMortarStrikesEventQuests = snapshot.Effective.MortarStrikes,
        showAllEventQuests = snapshot.Effective.OtherEvents
    };

    private static object BuildVisibilityPostPayload(EffectiveQuestVisibilitySnapshot snapshot, bool kicked) => new
    {
        ok = true,
        kicked,
        christmasMode = snapshot.Configured.ChristmasMode,
        halloweenMode = snapshot.Configured.HalloweenMode,
        mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
        otherEventsMode = snapshot.Configured.OtherEventsMode,
        showArenaQuests = snapshot.Configured.ShowArenaQuests,
        effective = BuildEffectiveVisibilityObject(snapshot.Effective),
        sptState = BuildSptStateObject(snapshot.SptState),
        showChristmasEventQuests = snapshot.Effective.Christmas,
        showHalloweenEventQuests = snapshot.Effective.Halloween,
        showMortarStrikesEventQuests = snapshot.Effective.MortarStrikes,
        showAllEventQuests = snapshot.Effective.OtherEvents
    };

    private static object BuildEffectiveVisibilityObject(ResolvedQuestVisibility effective) => new
    {
        christmas = effective.Christmas,
        halloween = effective.Halloween,
        mortarStrikes = effective.MortarStrikes,
        otherEvents = effective.OtherEvents,
        arena = effective.Arena
    };

    private static object BuildSptStateObject(SptSeasonalState sptState) => new
    {
        automaticDetectionEnabled = sptState.AutomaticDetectionEnabled,
        christmasActive = sptState.ChristmasActive,
        halloweenActive = sptState.HalloweenActive,
        showNonSeasonalEventQuests = sptState.ShowNonSeasonalEventQuests
    };

    private static bool TryReadVisibilityMode(
        JsonElement root,
        string modePropertyName,
        string legacyBoolPropertyName,
        string currentValue,
        out string mode)
    {
        if (TryGetPropertyIgnoreCase(root, modePropertyName, out var modeProp))
        {
            if (modeProp.ValueKind != JsonValueKind.String
                || !EventVisibilityModes.TryNormalize(modeProp.GetString(), out mode))
            {
                mode = string.Empty;
                return false;
            }

            return true;
        }

        if (TryGetPropertyIgnoreCase(root, legacyBoolPropertyName, out var boolProp))
        {
            var currentBool = string.Equals(currentValue, EventVisibilityModes.Show, StringComparison.OrdinalIgnoreCase);
            var parsedBool = ParseBoolProperty(boolProp, currentBool);
            mode = EventVisibilityModes.FromLegacyBool(parsedBool);
            return true;
        }

        mode = currentValue;
        return true;
    }

    private static bool TryParseStringArray(
        JsonElement root,
        string propertyName,
        out bool isPresent,
        out List<string>? values)
    {
        if (!TryGetPropertyIgnoreCase(root, propertyName, out var prop))
        {
            isPresent = false;
            values = null;
            return true;
        }

        isPresent = true;
        if (prop.ValueKind != JsonValueKind.Array)
        {
            values = null;
            return false;
        }

        var list = new List<string>(prop.GetArrayLength());
        foreach (var entry in prop.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
            {
                values = null;
                return false;
            }

            var value = entry.GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                list.Add(value);
            }
        }

        values = list;
        return true;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement property)
    {
        if (element.TryGetProperty(name, out property))
        {
            return true;
        }

        foreach (var candidate in element.EnumerateObject())
        {
            if (candidate.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                property = candidate.Value;
                return true;
            }
        }

        property = default;
        return false;
    }

    private static bool ReadBool(JsonElement element, string name, bool defaultValue)
    {
        if (!TryGetPropertyIgnoreCase(element, name, out var property))
        {
            return defaultValue;
        }

        return ParseBoolProperty(property, defaultValue);
    }

    private static bool ParseBoolProperty(JsonElement property, bool defaultValue)
        => property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => QuestBoardEndpointUtilities.ParseBool(property.GetString(), defaultValue),
            _ => defaultValue
        };

    private static string ReadString(JsonElement element, string name, string defaultValue)
    {
        if (!TryGetPropertyIgnoreCase(element, name, out var property))
        {
            return defaultValue;
        }

        return property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? defaultValue
            : defaultValue;
    }
}
