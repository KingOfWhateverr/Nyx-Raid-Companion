using System;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardSettingsEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.UnderRoot("api/settings/quest-visibility"), async context =>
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
        });

        app.MapPost(QuestBoardRoutes.UnderRoot("api/settings/quest-visibility"), async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

                using var doc = await JsonDocument.ParseAsync(context.Request.Body);
                var root = doc.RootElement;

                static bool ReadBool(JsonElement element, string name, bool defaultValue)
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
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/settings/locale"), async context =>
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
        });

        app.MapPost(QuestBoardRoutes.UnderRoot("api/settings/locale"), async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();

                using var doc = await JsonDocument.ParseAsync(context.Request.Body);
                var root = doc.RootElement;

                string ReadString(JsonElement element, string name, string defaultValue)
                {
                    if (!element.TryGetProperty(name, out var property))
                    {
                        return defaultValue;
                    }

                    return property.ValueKind == JsonValueKind.String
                        ? property.GetString() ?? defaultValue
                        : defaultValue;
                }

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
        });
    }
}
