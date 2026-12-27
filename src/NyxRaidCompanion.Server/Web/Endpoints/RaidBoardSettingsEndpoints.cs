using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Traders;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardSettingsEndpoints
{
    internal static async Task HandleTaskVisibilityGetAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<TaskVisibilityStore>();
            var seasonalResolver = context.RequestServices.GetRequiredService<SptSeasonalEventVisibilityResolver>();
            var snapshot = seasonalResolver.Resolve(store.Get());
            var includeLegacyKeys = IsLegacyVisibilityRoute(context);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(BuildVisibilityGetPayload(snapshot, includeLegacyKeys));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "task-visibility GET store unavailable", ex);
            context.Response.StatusCode = 503;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "settings_store_unavailable" });
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "task-visibility GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "task_visibility_get_failed" });
        }
    }

    internal static async Task HandleTaskVisibilityPostAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardEndpointUtilities.WriteHostOnlyForbiddenIfRemoteAsync(context))
            {
                return;
            }

            var store = context.RequestServices.GetRequiredService<TaskVisibilityStore>();
            var seasonalResolver = context.RequestServices.GetRequiredService<SptSeasonalEventVisibilityResolver>();
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();

            using var bodyRead = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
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

            if (root.EnumerateObject().Any(property =>
                    !property.Name.Equals("christmasMode", StringComparison.OrdinalIgnoreCase)
                    && !property.Name.Equals("halloweenMode", StringComparison.OrdinalIgnoreCase)
                    && !property.Name.Equals("mortarStrikesMode", StringComparison.OrdinalIgnoreCase)
                    && !property.Name.Equals("otherEventsMode", StringComparison.OrdinalIgnoreCase)
                    && !property.Name.Equals("showArenaTasks", StringComparison.OrdinalIgnoreCase)
                    && !property.Name.Equals("showArenaQuests", StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_visibility_property" });
                return;
            }

            if (!TryReadVisibilityMode(root, "christmasMode", string.Empty, out var parsedChristmasMode)
                || !TryReadVisibilityMode(root, "halloweenMode", string.Empty, out var parsedHalloweenMode)
                || !TryReadVisibilityMode(root, "mortarStrikesMode", string.Empty, out var parsedMortarStrikesMode)
                || !TryReadVisibilityMode(root, "otherEventsMode", string.Empty, out var parsedOtherEventsMode))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_visibility_mode" });
                return;
            }

            var updated = store.Update(current =>
            {
                var christmasMode = TryGetPropertyIgnoreCase(root, "christmasMode", out _)
                    ? parsedChristmasMode
                    : current.ChristmasMode;
                var halloweenMode = TryGetPropertyIgnoreCase(root, "halloweenMode", out _)
                    ? parsedHalloweenMode
                    : current.HalloweenMode;
                var mortarStrikesMode = TryGetPropertyIgnoreCase(root, "mortarStrikesMode", out _)
                    ? parsedMortarStrikesMode
                    : current.MortarStrikesMode;
                var otherEventsMode = TryGetPropertyIgnoreCase(root, "otherEventsMode", out _)
                    ? parsedOtherEventsMode
                    : current.OtherEventsMode;

                return new TaskVisibilityStore.TaskVisibilitySettingsDto(
                    schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
                    christmasMode: christmasMode,
                    halloweenMode: halloweenMode,
                    mortarStrikesMode: mortarStrikesMode,
                    otherEventsMode: otherEventsMode,
                    showArenaTasks: ReadBool(root, "showArenaTasks",
                        ReadBool(root, "showArenaQuests", current.ShowArenaTasks)));
            });

            var snapshot = seasonalResolver.Resolve(updated);
            context.RequestServices.GetService<RaidBoardSnapshotCache>()?.Clear();
            var kicked = provider.TryKickoffRebuildAsync("settings.task_visibility");
            var includeLegacyKeys = IsLegacyVisibilityRoute(context);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(BuildVisibilityPostPayload(snapshot, kicked, includeLegacyKeys));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "task-visibility POST", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "task-visibility POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "task_visibility_post_failed" });
        }
    }

    internal static async Task HandleLocaleGetAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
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
            var current = discovery.TryResolveSupportedLocaleCode(storedCode, out var localeCode)
                ? localeCode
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "locale GET store unavailable", ex);
            context.Response.StatusCode = 503;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "settings_store_unavailable" });
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "locale GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_get_failed" });
        }
    }

    internal static async Task HandleLocalePostAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardEndpointUtilities.WriteHostOnlyForbiddenIfRemoteAsync(context))
            {
                return;
            }

            var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
            var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();
            var localeCatalog = context.RequestServices.GetRequiredService<SptLocaleCatalog>();
            var assortUnlockIndex = context.RequestServices.GetRequiredService<TraderTaskAssortUnlockIndex>();
            var serviceUnlockIndex = context.RequestServices.GetRequiredService<TraderTaskServiceUnlockIndex>();
            var hideoutProductionUnlockIndex = context.RequestServices.GetRequiredService<HideoutTaskProductionUnlockIndex>();
            var snapshotCache = context.RequestServices.GetRequiredService<RaidBoardSnapshotCache>();
            var provider = context.RequestServices.GetRequiredService<TaskIndexProvider>();

            using var bodyRead = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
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
            context.RequestServices.GetService<Story.StoryIndexProvider>()?.Invalidate();
            context.RequestServices.GetService<SptAchievementCatalog>()?.Invalidate();
            snapshotCache.Clear();

            var kicked = provider.TryKickoffRebuildAsync("settings.locale");
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, localeCode = applied, kicked });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "locale POST", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "locale POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_post_failed" });
        }
    }

    internal static async Task HandleProfilePostAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardEndpointUtilities.WriteHostOnlyForbiddenIfRemoteAsync(context))
            {
                return;
            }

            using var bodyRead = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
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

            if (!TryReadOptionalProfileId(root, out var requestedProfileId))
            {
                await WriteInvalidProfileIdAsync(context);
                return;
            }

            var profileId = requestedProfileId ?? string.Empty;

            var resolver = context.RequestServices.GetRequiredService<SelectedPmcProfileResolver>();
            if (!resolver.SetSelectedProfileId(profileId, out var resolved))
            {
                await WriteProfileNotFoundAsync(context);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "profile POST", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "profile POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "profile_post_failed" });
        }
    }

    internal static async Task HandlePinsGetAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<PinnedTasksStore>();
            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            if (!TryResolveSettingsProfileId(context, requestedProfileId, out var profileId))
            {
                await WriteProfileNotFoundAsync(context);
                return;
            }

            var (pinnedTaskIds, pinnedHideoutTargets, pinnedCraftIds, pinnedCraftUnlockIds, pinnedItemTpls, pinnedAchievementIds, pinnedEndingId, initialized) = store.GetFullPinsSnapshotComplete(profileId);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId = profileId ?? string.Empty,
                pinnedTaskIds,
                pinnedHideoutTargets,
                pinnedCraftIds,
                pinnedCraftUnlockIds,
                pinnedItemTpls,
                pinnedAchievementIds,
                pinnedEndingId,
                initialized,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "pins GET", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "pins GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "pins_get_failed" });
        }
    }

    internal static async Task HandlePinsPostAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<PinnedTasksStore>();

            using var bodyRead = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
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

            if (!TryReadOptionalProfileId(root, out var requestedProfileId))
            {
                await WriteInvalidProfileIdAsync(context);
                return;
            }

            if (string.IsNullOrWhiteSpace(requestedProfileId) && !RaidBoardEndpointUtilities.IsLocalHostRequest(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "no_profile_selected" });
                return;
            }

            var taskIdsProperty = TryGetPropertyIgnoreCase(root, "pinnedTaskIds", out _)
                ? "pinnedTaskIds"
                : "pinnedQuestIds";
            if (!TryParseStringArray(root, taskIdsProperty, out var hasTaskIds, out var parsedTaskIds))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_task_ids" });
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

            if (!TryParseStringArray(root, "pinnedCraftUnlockIds", out var hasCraftUnlockIds, out var parsedCraftUnlockIds))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_craft_unlock_ids" });
                return;
            }

            if (!TryParseStringArray(root, "pinnedItemTpls", out var hasItemTpls, out var parsedItemTpls))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_item_tpls" });
                return;
            }

            if (!TryParseStringArray(root, "pinnedAchievementIds", out var hasAchievementIds, out var parsedAchievementIds))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_achievement_ids" });
                return;
            }

            var hasEndingId = TryGetPropertyIgnoreCase(root, "pinnedEndingId", out var endingProp);
            string? parsedEndingId = null;
            if (hasEndingId)
            {
                if (endingProp.ValueKind == JsonValueKind.String)
                {
                    parsedEndingId = endingProp.GetString();
                }
                else if (endingProp.ValueKind != JsonValueKind.Null)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_ending_id" });
                    return;
                }
            }

            if (!hasTaskIds && !hasHideoutTargets && !hasCraftIds && !hasCraftUnlockIds && !hasItemTpls && !hasAchievementIds && !hasEndingId)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_pinned_task_ids" });
                return;
            }

            if (!TryResolveSettingsProfileId(context, requestedProfileId, out var profileId))
            {
                await WriteProfileNotFoundAsync(context);
                return;
            }

            if (string.IsNullOrWhiteSpace(profileId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "no_profile_selected" });
                return;
            }

            var (savedTaskIds, savedHideoutTargets, savedCraftIds, savedCraftUnlockIds, savedItemTpls, savedAchievementIds, savedEndingId) = store.UpdateProfilePinsComplete(
                profileId,
                updateTasks: hasTaskIds,
                taskIds: parsedTaskIds,
                updateHideout: hasHideoutTargets,
                hideoutTargets: parsedHideoutTargets,
                updateCrafts: hasCraftIds,
                craftIds: parsedCraftIds,
                updateCraftUnlocks: hasCraftUnlockIds,
                craftUnlockIds: parsedCraftUnlockIds,
                itemTpls: hasItemTpls ? parsedItemTpls : null,
                achievementIds: hasAchievementIds ? parsedAchievementIds : null,
                updateEnding: hasEndingId,
                endingId: parsedEndingId);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId,
                pinnedTaskIds = savedTaskIds,
                pinnedHideoutTargets = savedHideoutTargets,
                pinnedCraftIds = savedCraftIds,
                pinnedCraftUnlockIds = savedCraftUnlockIds,
                pinnedItemTpls = savedItemTpls,
                pinnedAchievementIds = savedAchievementIds,
                pinnedEndingId = savedEndingId,
                initialized = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "pins POST", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "pins POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "pins_post_failed" });
        }
    }

    internal static async Task HandleNotesGetAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<TaskNotesStore>();
            var requestedProfileId = context.Request.Query["profileId"].FirstOrDefault();
            if (!TryResolveSettingsProfileId(context, requestedProfileId, out var profileId))
            {
                await WriteProfileNotFoundAsync(context);
                return;
            }

            var (notes, initialized) = store.GetNotesSnapshot(profileId);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId = profileId ?? string.Empty,
                notes,
                initialized,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "notes GET", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "notes GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "notes_get_failed" });
        }
    }

    internal static async Task HandleNotesPostAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<TaskNotesStore>();

            using var bodyRead = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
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

            if (!TryReadOptionalProfileId(root, out var requestedProfileId))
            {
                await WriteInvalidProfileIdAsync(context);
                return;
            }

            if (string.IsNullOrWhiteSpace(requestedProfileId) && !RaidBoardEndpointUtilities.IsLocalHostRequest(context))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "no_profile_selected" });
                return;
            }

            if (!TryResolveSettingsProfileId(context, requestedProfileId, out var profileId))
            {
                await WriteProfileNotFoundAsync(context);
                return;
            }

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
                    initialized = true,
                });
                return;
            }

            var taskIdProperty = TryGetPropertyIgnoreCase(root, "taskId", out _) ? "taskId" : "questId";
            var taskId = ReadString(root, taskIdProperty, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(taskId))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_task_id" });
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

            var updated = store.SetNote(profileId, taskId, note, out var limitReached);
            context.Response.Headers["Cache-Control"] = "no-store";
            if (limitReached)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "note_limit_reached" });
                return;
            }

            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                profileId,
                notes = updated,
                initialized = true,
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "notes POST", ex);
            await WriteSettingsStoreUnavailableAsync(context);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "notes POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "notes_post_failed" });
        }
    }

    private static bool TryReadOptionalProfileId(JsonElement root, out string? requestedProfileId)
    {
        requestedProfileId = null;
        if (!TryGetPropertyIgnoreCase(root, "profileId", out var property))
        {
            return true;
        }

        if (property.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (property.ValueKind == JsonValueKind.String)
        {
            requestedProfileId = property.GetString();
            return true;
        }

        return false;
    }

    private static bool TryResolveSettingsProfileId(
        HttpContext context,
        string? rawRequestedProfileId,
        out string? resolvedProfileId)
    {
        var trimmed = rawRequestedProfileId?.Trim();
        var resolver = context.RequestServices.GetService<SelectedPmcProfileResolver>();
        var catalog = context.RequestServices.GetService<ProfileCatalogProvider>();

        if (!string.IsNullOrWhiteSpace(trimmed))
        {
            if (resolver is not null)
            {
                var candidate = resolver.Resolve(trimmed).ProfileId;
                if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedProfileId = candidate;
                    return true;
                }

                resolvedProfileId = null;
                return false;
            }

            if (catalog is not null)
            {
                var match = catalog.Build().Profiles.FirstOrDefault(
                    p => string.Equals(p.ProfileId, trimmed, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    resolvedProfileId = match.ProfileId;
                    return true;
                }

                resolvedProfileId = null;
                return false;
            }

            resolvedProfileId = trimmed;
            return true;
        }

        if (resolver is not null)
        {
            resolvedProfileId = resolver.Resolve(null).ProfileId;
            return true;
        }

        resolvedProfileId = catalog?.Build().SelectedProfileId ?? string.Empty;
        return true;
    }

    private static Task WriteInvalidProfileIdAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_profile_id" });
    }

    private static Task WriteProfileNotFoundAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new { ok = false, error = "profile_not_found" });
    }

    private static Task WriteSettingsStoreUnavailableAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers["Cache-Control"] = "no-store";
        return context.Response.WriteAsJsonAsync(new { ok = false, error = "settings_store_unavailable" });
    }

    private static bool IsLegacyVisibilityRoute(HttpContext context)
        => context.Request.Path.Value?.EndsWith("/quest-visibility", StringComparison.OrdinalIgnoreCase) == true;

    private static object BuildVisibilityGetPayload(EffectiveTaskVisibilitySnapshot snapshot, bool includeLegacyKeys)
        => includeLegacyKeys
            ? new
            {
                christmasMode = snapshot.Configured.ChristmasMode,
                halloweenMode = snapshot.Configured.HalloweenMode,
                mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
                otherEventsMode = snapshot.Configured.OtherEventsMode,
                showArenaTasks = snapshot.Configured.ShowArenaTasks,
                showArenaQuests = snapshot.Configured.ShowArenaTasks,
                effective = BuildEffectiveVisibilityObject(snapshot.Effective),
                sptState = BuildSptStateObject(snapshot.SptState, includeLegacyKeys: true)
            }
            : new
            {
                christmasMode = snapshot.Configured.ChristmasMode,
                halloweenMode = snapshot.Configured.HalloweenMode,
                mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
                otherEventsMode = snapshot.Configured.OtherEventsMode,
                showArenaTasks = snapshot.Configured.ShowArenaTasks,
                effective = BuildEffectiveVisibilityObject(snapshot.Effective),
                sptState = BuildSptStateObject(snapshot.SptState, includeLegacyKeys: false)
            };

    private static object BuildVisibilityPostPayload(EffectiveTaskVisibilitySnapshot snapshot, bool kicked, bool includeLegacyKeys)
        => includeLegacyKeys
            ? new
            {
                ok = true,
                kicked,
                christmasMode = snapshot.Configured.ChristmasMode,
                halloweenMode = snapshot.Configured.HalloweenMode,
                mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
                otherEventsMode = snapshot.Configured.OtherEventsMode,
                showArenaTasks = snapshot.Configured.ShowArenaTasks,
                showArenaQuests = snapshot.Configured.ShowArenaTasks,
                effective = BuildEffectiveVisibilityObject(snapshot.Effective),
                sptState = BuildSptStateObject(snapshot.SptState, includeLegacyKeys: true)
            }
            : new
            {
                ok = true,
                kicked,
                christmasMode = snapshot.Configured.ChristmasMode,
                halloweenMode = snapshot.Configured.HalloweenMode,
                mortarStrikesMode = snapshot.Configured.MortarStrikesMode,
                otherEventsMode = snapshot.Configured.OtherEventsMode,
                showArenaTasks = snapshot.Configured.ShowArenaTasks,
                effective = BuildEffectiveVisibilityObject(snapshot.Effective),
                sptState = BuildSptStateObject(snapshot.SptState, includeLegacyKeys: false)
            };

    private static object BuildEffectiveVisibilityObject(ResolvedTaskVisibility effective) => new
    {
        christmas = effective.Christmas,
        halloween = effective.Halloween,
        mortarStrikes = effective.MortarStrikes,
        otherEvents = effective.OtherEvents,
        arena = effective.Arena
    };

    private static object BuildSptStateObject(SptSeasonalState sptState, bool includeLegacyKeys)
        => includeLegacyKeys
            ? new
            {
                automaticDetectionEnabled = sptState.AutomaticDetectionEnabled,
                christmasActive = sptState.ChristmasActive,
                halloweenActive = sptState.HalloweenActive,
                showNonSeasonalEventTasks = sptState.ShowNonSeasonalEventTasks,
                showNonSeasonalEventQuests = sptState.ShowNonSeasonalEventTasks
            }
            : new
            {
                automaticDetectionEnabled = sptState.AutomaticDetectionEnabled,
                christmasActive = sptState.ChristmasActive,
                halloweenActive = sptState.HalloweenActive,
                showNonSeasonalEventTasks = sptState.ShowNonSeasonalEventTasks
            };

    private static bool TryReadVisibilityMode(
        JsonElement root,
        string modePropertyName,
        string currentValue,
        out string mode)
    {
        if (!TryGetPropertyIgnoreCase(root, modePropertyName, out var modeProp))
        {
            mode = currentValue;
            return true;
        }

        if (modeProp.ValueKind != JsonValueKind.String
            || !EventVisibilityModes.TryNormalize(modeProp.GetString(), out mode))
        {
            mode = string.Empty;
            return false;
        }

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
            JsonValueKind.String => RaidBoardEndpointUtilities.ParseBool(property.GetString(), defaultValue),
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
