using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Util;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardSettingsEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.UnderRoot("api/settings/quest-visibility"), context => HandleQuestVisibilityGetAsync(context, logger));
        app.MapPost(QuestBoardRoutes.UnderRoot("api/settings/quest-visibility"), context => HandleQuestVisibilityPostAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/settings/locale"), context => HandleLocaleGetAsync(context, logger));
        app.MapPost(QuestBoardRoutes.UnderRoot("api/settings/locale"), context => HandleLocalePostAsync(context, logger));
        app.MapPost(QuestBoardRoutes.UnderRoot("api/settings/profile"), context => HandleProfilePostAsync(context, logger));
    }

    private static async Task HandleQuestVisibilityGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
            var settings = store.Get();

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                showAllEventQuests = settings.ShowAllEventQuests,
                showChristmasEventQuests = settings.ShowChristmasEventQuests,
                showHalloweenEventQuests = settings.ShowHalloweenEventQuests,
                showMortarStrikesEventQuests = settings.ShowMortarStrikesEventQuests,
                showArenaQuests = settings.ShowArenaQuests
            });
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] quest-visibility GET failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_get_failed" });
        }
    }

    private static async Task HandleQuestVisibilityPostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

            using var doc = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);
            if (doc is null)
            {
                await WriteInvalidJsonResponseAsync(context);
                return;
            }

            var root = doc.RootElement;

            var current = store.Get();
            var updated = new QuestVisibilityStore.QuestVisibilitySettingsDto(
                ShowAllEventQuests: ReadBool(root, "showAllEventQuests", current.ShowAllEventQuests),
                ShowChristmasEventQuests: ReadBool(root, "showChristmasEventQuests", current.ShowChristmasEventQuests),
                ShowHalloweenEventQuests: ReadBool(root, "showHalloweenEventQuests", current.ShowHalloweenEventQuests),
                ShowMortarStrikesEventQuests: ReadBool(root, "showMortarStrikesEventQuests", current.ShowMortarStrikesEventQuests),
                ShowArenaQuests: ReadBool(root, "showArenaQuests", current.ShowArenaQuests));

            store.Save(updated);

            var kicked = provider.TryKickoffRebuildAsync("settings.quest_visibility");
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, kicked });
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] quest-visibility POST failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_post_failed" });
        }
    }

    private static async Task HandleLocaleGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
            var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();

            var available = discovery.DiscoverGlobalLocaleCodes();
            var enabled = available.Where(x => string.Equals(x, "en", StringComparison.OrdinalIgnoreCase)).ToList();
            if (enabled.Count == 0)
            {
                enabled.Add("en");
            }

            var current = store.Get().LocaleCode;
            if (!string.Equals(current, "en", StringComparison.OrdinalIgnoreCase))
            {
                current = "en";
            }

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                currentLocaleCode = current,
                availableLocaleCodes = available,
                enabledLocaleCodes = enabled
            });
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] locale GET failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_get_failed" });
        }
    }

    private static async Task HandleLocalePostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();

            using var doc = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);
            if (doc is null)
            {
                await WriteInvalidJsonResponseAsync(context);
                return;
            }

            var root = doc.RootElement;

            var requested = ReadString(root, "localeCode", store.Get().LocaleCode);
            var normalized = (requested ?? string.Empty).Trim();
            var applied = string.Equals(normalized, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "en";

            store.Save(new LocaleSettingsStore.LocaleSettingsDto(LocaleCode: applied));

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, localeCode = applied });
        }
        catch (Exception ex)
        {
            logger.Error($"[Nyx''s Quest Tracker] locale POST failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_post_failed" });
        }
    }

    private static async Task HandleProfilePostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            using var doc = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);
            if (doc is null)
            {
                await WriteInvalidJsonResponseAsync(context);
                return;
            }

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
            logger.Error($"[Nyx''s Quest Tracker] profile POST failed: {ex}");
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "profile_post_failed" });
        }
    }

    private static bool ReadBool(JsonElement element, string name, bool defaultValue)
    {
        if (!element.TryGetProperty(name, out var property))
        {
            return defaultValue;
        }

        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => QuestBoardEndpointUtilities.ParseBool(property.GetString(), defaultValue),
            _ => defaultValue
        };
    }

    private static string ReadString(JsonElement element, string name, string defaultValue)
    {
        if (!element.TryGetProperty(name, out var property))
        {
            return defaultValue;
        }

        return property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? defaultValue
            : defaultValue;
    }

    private static async Task WriteInvalidJsonResponseAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        context.Response.Headers["Cache-Control"] = "no-store";
        await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" });
    }
}
