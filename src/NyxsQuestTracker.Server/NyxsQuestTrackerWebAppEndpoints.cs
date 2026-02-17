using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.External;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Maps;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Web;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

namespace NyxsQuestTracker.Server;

/// <summary>
/// Web-app build hook used by SPT to allow mods to register web UI endpoints.
/// </summary>
[Injectable]
public sealed class NyxsQuestTrackerWebAppEndpoints : IOnWebAppBuildModAsync
{
    private const string UiRoot = "/questboard";

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly QuestBoardStateService _state;

    /// <summary>
    /// Initializes QuestBoard endpoint registration.
    /// </summary>
    /// <param name="state">State service (index/status/cache).</param>    /// <param name="logger">SPT logger.</param>
    public NyxsQuestTrackerWebAppEndpoints(
        QuestBoardStateService state,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _state = state;
        _logger = logger;
    }

    /// <summary>
    /// Registers QuestBoard endpoints onto an <see cref="IEndpointRouteBuilder"/>.
    /// </summary>
    /// <remarks>
    /// This overload is used when SPT exposes only the route builder abstraction.
    /// </remarks>
    /// <param name="endpoints">Route builder to attach endpoints to.</param>
    public void Register(IEndpointRouteBuilder endpoints)
    {
        RegisterEndpoints(endpoints);
    }

    /// <inheritdoc />
    public Task OnWebAppBuildAsync()
    {
        return Task.CompletedTask;
    }


    internal void RegisterEndpoints(IEndpointRouteBuilder app)
    {
        // UI and dev tooling paths should use ASP.NET WebApplication endpoints.

        app.MapGet(UiRoot, async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var mapLocale = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Localization.MapLocaleResolver>();
                var traderLocale = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Localization.TraderLocaleResolver>();
                var forceRebuild = ParseBool(context.Request.Query["rebuild"].FirstOrDefault(), defaultValue: false);
                var url = context.Request.Path + context.Request.QueryString;

                // Determine view early so Settings can render using the shared QuestBoard render flow.
                var view = context.Request.Query["view"].FirstOrDefault();
                QuestIndexProvider.IndexBuildStateSnapshot? indexState = null;
                if (string.Equals(view, "settings", StringComparison.OrdinalIgnoreCase))
                {
                    indexState = provider.GetIndexBuildStateSnapshot();
                }

                var snapshot = provider.GetOrBuildTree(forceRebuild);
                var traderAvatars = context.RequestServices.GetRequiredService<TraderAvatarResolver>();

                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsync(QuestBoardPageRenderer.Render(url, snapshot, mapLocale, traderLocale, traderAvatars, indexState: indexState));
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] UI render failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "ui_render_failed" });
            }
        });

        // Settings API: quest visibility (event quests)
        app.MapGet($"{UiRoot}/api/settings/quest-visibility", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
                var s = store.Get();

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    showAllEventQuests = s.ShowAllEventQuests,
                    showChristmasEventQuests = s.ShowChristmasEventQuests,
                    showHalloweenEventQuests = s.ShowHalloweenEventQuests,
                    showMortarStrikesEventQuests = s.ShowMortarStrikesEventQuests
                });
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] quest-visibility GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_get_failed" });
            }
        });

        app.MapPost($"{UiRoot}/api/settings/quest-visibility", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<QuestVisibilityStore>();
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

                using var doc = await JsonDocument.ParseAsync(context.Request.Body);
                var root = doc.RootElement;

                static bool ReadBool(JsonElement e, string name, bool defaultValue)
                {
                    if (!e.TryGetProperty(name, out var p)) return defaultValue;
                    return p.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        JsonValueKind.String => ParseBool(p.GetString(), defaultValue),
                        _ => defaultValue
                    };
                }

                var cur = store.Get();
                var updated = new QuestVisibilityStore.QuestVisibilitySettingsDto(
                    ShowAllEventQuests: ReadBool(root, "showAllEventQuests", cur.ShowAllEventQuests),
                    ShowChristmasEventQuests: ReadBool(root, "showChristmasEventQuests", cur.ShowChristmasEventQuests),
                    ShowHalloweenEventQuests: ReadBool(root, "showHalloweenEventQuests", cur.ShowHalloweenEventQuests),
                    ShowMortarStrikesEventQuests: ReadBool(root, "showMortarStrikesEventQuests", cur.ShowMortarStrikesEventQuests));

                store.Save(updated);

                var kicked = provider.TryKickoffRebuildAsync("settings.quest_visibility");
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = true, kicked });
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] quest-visibility POST failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_visibility_post_failed" });
            }
        });


        // Settings API: locale selection (discovered from global locale packs; only en enabled for now)
        app.MapGet("{UiRoot}/api/settings/locale", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
                var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();

                var available = discovery.DiscoverGlobalLocaleCodes();
                // Only English is enabled for now.
                var enabled = available.Where(x => string.Equals(x, "en", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (enabled.Length == 0)
                {
                    enabled = new[] { "en" };
                }

                var cur = store.Get();
                var curCode = string.Equals(cur.LocaleCode, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "en";

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    currentLocaleCode = curCode,
                    availableLocaleCodes = available,
                    enabledLocaleCodes = enabled
                });
            }
            catch (Exception ex)
            {
                _logger.Error("[Nyxs Quest Tracker] locale GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_get_failed" });
            }
        });

        app.MapPost("{UiRoot}/api/settings/locale", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();

                using var doc = await JsonDocument.ParseAsync(context.Request.Body);
                var root = doc.RootElement;

                var requested = "en";
                if (root.TryGetProperty("localeCode", out var p) && p.ValueKind == JsonValueKind.String)
                {
                    requested = (p.GetString() ?? "en").Trim();
                }

                // Only English is enabled for now; force to en.
                var saved = string.Equals(requested, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "en";
                store.Save(new LocaleSettingsStore.LocaleSettingsDto(saved));

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = true, localeCode = saved });
            }
            catch (Exception ex)
            {
                _logger.Error("[Nyxs Quest Tracker] locale POST failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_post_failed" });
            }
        });









        // Settings API: locale (language)
        app.MapGet($"{UiRoot}/api/settings/locale", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();
                var discovery = context.RequestServices.GetRequiredService<SptGlobalLocaleDiscovery>();

                var s = store.Get();
                var available = discovery.DiscoverGlobalLocaleCodes();

                // Patch 3 constraint: only English is enabled for now.
                var enabled = available.Where(x => string.Equals(x, "en", StringComparison.OrdinalIgnoreCase)).ToList();
                if (enabled.Count == 0)
                {
                    enabled.Add("en");
                }

                var current = s.LocaleCode;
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
                _logger.Error($"[Nyx''s Quest Tracker] locale GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_get_failed" });
            }
        });

        app.MapPost($"{UiRoot}/api/settings/locale", async context =>
        {
            try
            {
                var store = context.RequestServices.GetRequiredService<LocaleSettingsStore>();

                using var doc = await JsonDocument.ParseAsync(context.Request.Body);
                var root = doc.RootElement;

                string ReadString(JsonElement e, string name, string defaultValue)
                {
                    if (!e.TryGetProperty(name, out var p)) return defaultValue;
                    if (p.ValueKind == JsonValueKind.String) return p.GetString() ?? defaultValue;
                    return defaultValue;
                }

                var requested = ReadString(root, "localeCode", store.Get().LocaleCode);
                var normalized = (requested ?? string.Empty).Trim();

                // Patch 3 constraint: only English is supported for now.
                var applied = string.Equals(normalized, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "en";

                store.Save(new LocaleSettingsStore.LocaleSettingsDto(LocaleCode: applied));

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = true, localeCode = applied });
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] locale POST failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "locale_post_failed" });
            }
        });
        // CSS is cache-friendly.
        app.MapGet($"{UiRoot}/css/site.css", async context =>
        {
            context.Response.ContentType = "text/css; charset=utf-8";
            context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
            await context.Response.WriteAsync(QuestBoardPageCss.Css);
        });

        // API: manual rebuild controls (used by Settings page)
        app.MapPost($"{UiRoot}/api/admin/rebuild", async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var started = provider.TryKickoffRebuildAsync("manual");

                context.Response.Headers["Cache-Control"] = "no-store";
                context.Response.StatusCode = 202;
                var state = ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    started,
                    state
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Manual rebuild endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_endpoint_failed" }, DumpJsonOptions);
            }
        });

        app.MapGet($"{UiRoot}/api/admin/rebuild/status", async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                context.Response.Headers["Cache-Control"] = "no-store";
                var state = ToIndexBuildStateSnapshot(provider.GetIndexBuildStateSnapshot());
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    state
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Rebuild status endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "rebuild_status_failed" }, DumpJsonOptions);
            }
        });

        // API: index endpoints registered here (ASP.NET) so query params are preserved.
        app.MapMethods($"{UiRoot}/api/index", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);

                var includeUnresolved =
                    GetBoolParam(context, body, "unresolved", defaultValue: false) ||
                    GetBoolParam(context, body, "includeUnresolved", defaultValue: false) ||
                    GetBoolParam(context, body, "includeUnresolvedQuestData", defaultValue: false);

                var writeFile =
                    GetBoolParam(context, body, "file", defaultValue: false) ||
                    GetBoolParam(context, body, "writeFile", defaultValue: false);

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

                if (!forceRebuild && provider.IsIndexBuildInProgress && !provider.TryGetCached(out _))
                {
                    context.Response.StatusCode = 503;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "index_unavailable_building",
                        state = provider.GetIndexBuildStateSnapshot()
                    }, DumpJsonOptions);
                    return;
                }
                var tree = provider.GetOrBuildTree(forceRebuild);

                context.Response.Headers["Cache-Control"] = "no-store";

                // Default behavior (no params): return tree index as-is.
                if (!includeUnresolved && !writeFile)
                {
                    await context.Response.WriteAsJsonAsync(tree);
                    return;
                }

                var unresolvedObjectives = tree.Traders
    .SelectMany(t => t.Quests.SelectMany(q => q.Objectives.Select(o => new
    {
        traderId = t.TraderId,
        traderName = t.Name,
        questId = q.QuestId,
        questTitle = q.Title,
        objective = o
    })))
    .Where(x => x.objective.Map is null ||
                (string.IsNullOrWhiteSpace(x.objective.Map.Id) && string.IsNullOrWhiteSpace(x.objective.Map.Name)))
    .ToList();

var unresolvedQuestIds = unresolvedObjectives
                    .Select(x => x.questId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                var rawDb = provider.GetRawQuestsFromDb();

                var unresolvedQuestData = unresolvedQuestIds
                    .Select(id => new { id, data = TryFilterRawQuestDb(rawDb, id) })
                    .Where(x => x.data is not null)
                    .ToDictionary(x => x.id, x => x.data!, StringComparer.OrdinalIgnoreCase);

                var payload = new
                {
                    ok = true,
                    index = tree,
                    unresolved = new
                    {
                        objectiveCount = unresolvedObjectives.Count,
                        questCount = unresolvedQuestIds.Count,
                        objectives = unresolvedObjectives,
                        quests = unresolvedQuestData
                    }
                };

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync("index_unresolved", payload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        unresolvedObjectiveCount = unresolvedObjectives.Count,
                        unresolvedQuestCount = unresolvedQuestIds.Count
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/index failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_failed" });
            }
        });

        // API: quest status overlay (Milestone 4)
        app.MapGet($"{UiRoot}/api/profiles", async context =>
        {
            try
            {
                var provider = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Status.ProfileCatalogProvider>();
                var dto = provider.Build();

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Profiles endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "profiles_endpoint_failed" }, DumpJsonOptions);
            }
        });

        app.MapGet($"{UiRoot}/api/status", async context =>
        {
            try
            {
                var profileId = context.Request.Query["profileId"].FirstOrDefault();

                var provider = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Status.ProfileQuestStatusSnapshotProvider>();
                var dto = provider.BuildStatusSnapshot(profileId);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Status endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "status_endpoint_failed" }, DumpJsonOptions);
            }
        });

        app.MapGet($"{UiRoot}/api/hideout", async context =>
        {
            try
            {
                var profileId = context.Request.Query["profileId"].FirstOrDefault();

                var provider = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Hideout.ProfileHideoutProgressSnapshotProvider>();
                var dto = provider.Build(profileId);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] Hideout endpoint failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "hideout_endpoint_failed" }, DumpJsonOptions);
            }
        });

        app.MapMethods($"{UiRoot}/api/v1/index", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);
                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

                if (!forceRebuild && provider.IsIndexBuildInProgress && !provider.TryGetCached(out _))
                {
                    context.Response.StatusCode = 503;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "index_unavailable_building",
                        state = provider.GetIndexBuildStateSnapshot()
                    }, DumpJsonOptions);
                    return;
                }
                var dto = provider.GetOrBuild(forceRebuild);

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/index failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_v1_failed" });
            }
        });

        app.MapGet($"{UiRoot}/ping", async context =>
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = true, nowUtc = DateTime.UtcNow.ToString("O") });
        });

        // Client ingest: quest zone catalog
        // Quest trigger zones are runtime client scene objects (TriggerWithId). The server accepts a
        // client-supplied catalog so the indexer can map zone identifiers to maps deterministically.
                app.MapGet($"{UiRoot}/api/v1/client/zones", async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                var catalog = context.RequestServices.GetRequiredService<QuestZoneCatalogService>();

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    snapshot = catalog.GetSnapshot()
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/client/zones GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_get_failed" }, DumpJsonOptions);
            }
        });

        app.MapPost($"{UiRoot}/api/v1/client/zones", async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                using var body = await TryParseJsonBodyAsync(context);
                if (body is null)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_body",
                        hint = "POST JSON body with mapId+zones or maps[]"
                    }, DumpJsonOptions);
                    return;
                }

                ClientZoneCatalogEnvelopeDto? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<ClientZoneCatalogEnvelopeDto>(body.RootElement.GetRawText(), DumpJsonOptions);
                }
                catch
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "invalid_json"
                    }, DumpJsonOptions);
                    return;
                }

                if (payload is null)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "invalid_payload"
                    }, DumpJsonOptions);
                    return;
                }

                var catalog = context.RequestServices.GetRequiredService<QuestZoneCatalogService>();

                var result = catalog.Apply(payload);
                if (!result.Ok)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = result.Error ?? "apply_failed"
                    }, DumpJsonOptions);
                    return;
                }

                var reindex =
                    GetBoolParam(context, body, "reindex", defaultValue: true) ||
                    GetBoolParam(context, body, "rebuild", defaultValue: true);

                if (reindex)
                {
                    var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                    provider.GetOrBuildTree(forceRebuild: true);
                }

                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);
                if (writeFile)
                {
                    await DebugDumpWriter.WriteJsonAsync("client-zone-catalog", new
                    {
                        ok = true,
                        reindexed = reindex,
                        result
                    }, DumpJsonOptions);
                }

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    reindexed = reindex,
                    result
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/client/zones POST failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_post_failed" }, DumpJsonOptions);
            }
        });


        // Debug: derived zone catalog (locale-based)
        app.MapGet($"{UiRoot}/api/v1/debug/derived-zones", async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                var catalog = context.RequestServices.GetRequiredService<QuestZoneCatalogService>();
                var snapshot = catalog.GetDerivedSnapshot();

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    snapshot
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/debug/derived-zones GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "derived_zones_get_failed" }, DumpJsonOptions);
            }
        });

        // Debug: runtime quest zone catalog (file-backed)
        app.MapGet($"{UiRoot}/api/v1/debug/quest-zones", async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                var fileCatalog = context.RequestServices.GetRequiredService<QuestZoneCatalogFileService>();
                fileCatalog.LoadOrCreate();
                var snapshot = fileCatalog.GetSnapshot();

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    snapshot
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/debug/quest-zones GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "quest_zones_get_failed" }, DumpJsonOptions);
            }
        });


        // Debug: locale-based guesses for UNASSIGNED quest zone tokens (does not mutate the catalog)
        app.MapGet($"{UiRoot}/api/v1/debug/unassigned-zone-locale-guesses", async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                var maxEvidence = 3;
                if (int.TryParse(context.Request.Query["maxEvidence"], out var parsed) && parsed > 0)
                {
                    maxEvidence = Math.Min(parsed, 25);
                }

                var writeFile = false;
                if (bool.TryParse(context.Request.Query["writeFile"], out var wf))
                {
                    writeFile = wf;
                }

                var svc = context.RequestServices.GetRequiredService<UnassignedZoneLocaleGuessService>();
                var report = svc.BuildReport(maxEvidencePerZone: maxEvidence);

                string? filePath = null;

                if (writeFile)
                {
                    filePath = await DebugDumpWriter.WriteJsonAsync("unassigned-zone-locale-guesses", report, DumpJsonOptions);
                }

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    wroteFile = writeFile,
                    filePath,
                    report
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /api/v1/debug/unassigned-zone-locale-guesses GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "unassigned_zone_locale_guesses_failed" }, DumpJsonOptions);
            }
        });

        // Debug: raw quest DB payloads (JsonUtil serialization to preserve MongoId/ObjectId strings).
        app.MapMethods($"{UiRoot}/api/debug/raw-quest-db", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var idParam = GetStringParam(context, body, "ids", "questIds", "questId", "id");
                var questIds = ParseCommaSeparatedIds(idParam);
                var writeFile =
                    GetBoolParam(context, body, "file", defaultValue: false) ||
                    GetBoolParam(context, body, "writeFile", defaultValue: false);
                if (questIds.Count == 0)
                {
                    context.Response.StatusCode = 400;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_quest_ids",
                        hint = "use ?ids=<id1,id2> (also accepts POST JSON body)"
                    }, DumpJsonOptions);
                    return;
                }

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var jsonUtil = context.RequestServices.GetRequiredService<JsonUtil>();
                var rawDb = provider.GetRawQuestsFromDb();

                var questIndex = rawDb
                    .Select(q => new { Quest = q, Id = q.Id.ToString() ?? string.Empty })
                    .Where(x => !string.IsNullOrWhiteSpace(x.Id))
                    .ToDictionary(x => x.Id, x => x.Quest, StringComparer.OrdinalIgnoreCase);

                var found = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
                var missing = new List<string>();

                foreach (var id in questIds)
                {
                    if (!questIndex.TryGetValue(id, out var quest))
                    {
                        missing.Add(id);
                        continue;
                    }

                    var json = jsonUtil.Serialize(quest) ?? "null";
                    using var doc = JsonDocument.Parse(json);
                    found[id] = doc.RootElement.Clone();
                }

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync("raw-quest-db", new
                    {
                        ok = true,
                        requestedCount = questIds.Count,
                        foundCount = found.Count,
                        missing,
                        quests = found
                    }, DumpJsonOptions);

                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        requestedCount = questIds.Count,
                        foundCount = found.Count,
                        missingCount = missing.Count
                    }, DumpJsonOptions);
                    return;
                }

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    requestedCount = questIds.Count,
                    foundCount = found.Count,
                    missing,
                    quests = found
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/raw-quest-db failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_raw_quest_db_failed" }, DumpJsonOptions);
            }
        });

        // Debug: quest payload (System.Text.Json serialization; may null MongoId/ObjectId fields).
        app.MapMethods($"{UiRoot}/api/debug/quest", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var questId = GetStringParam(context, body, "questId", "id");
                if (string.IsNullOrWhiteSpace(questId))
                {
                    context.Response.StatusCode = 400;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_quest_id",
                        hint = "use ?questId=<questId> (also accepts POST JSON body)"
                    }, DumpJsonOptions);
                    return;
                }

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var rawDb = provider.GetRawQuestsFromDb();
                var quest = rawDb.FirstOrDefault(q => q.Id.ToString().Equals(questId, StringComparison.OrdinalIgnoreCase));
                if (quest is null)
                {
                    context.Response.StatusCode = 404;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new { ok = true, found = false, questId }, DumpJsonOptions);
                    return;
                }

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    found = true,
                    questId,
                    quest
                }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/quest failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_quest_failed" }, DumpJsonOptions);
            }
        });


        // Debug: quest locales dump
        app.MapMethods($"{UiRoot}/api/debug/quest-locales", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var questId = GetStringParam(context, body, "questId", "id");
                var objId = GetStringParam(context, body, "objId", "objectiveId", "conditionId");
                var includeObjectives = GetBoolParam(context, body, "includeObjectives", defaultValue: true);
                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);
                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);

                if (string.IsNullOrWhiteSpace(questId) && string.IsNullOrWhiteSpace(objId))
                {
                    context.Response.StatusCode = 400;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_required_param",
                        hint = "use ?questId=<questId> or ?objId=<objectiveId> (also accepts POST JSON body)",
                    });
                    return;
                }

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

                if (!string.IsNullOrWhiteSpace(questId))
                {
                    var diagnostics = provider.TryGetQuestDiagnostics(questId!, forceRebuild);
                    if (diagnostics == null)
                    {
                        context.Response.StatusCode = 404;
                        context.Response.Headers["Cache-Control"] = "no-store";
                        await context.Response.WriteAsJsonAsync(new { ok = true, found = false, questId });
                        return;
                    }

                    var dump = provider.GetQuestLocalesDump(questId!, includeObjectives, forceRebuild);
                    var payload = new
                    {
                        ok = true,
                        found = true,
                        questId = dump.QuestId,
                        questName = diagnostics.Name,
                        traderId = diagnostics.TraderId,
                        entryCount = dump.Entries.Count,
                        entries = dump.Entries
                    };

                    context.Response.Headers["Cache-Control"] = "no-store";

                    if (writeFile)
                    {
                        var filePath = await DebugDumpWriter.WriteJsonAsync($"quest-locales_{dump.QuestId}", payload, DumpJsonOptions);
                        await context.Response.WriteAsJsonAsync(new
                        {
                            ok = true,
                            wroteFile = true,
                            filePath,
                            questId = dump.QuestId,
                            entryCount = dump.Entries.Count
                        }, DumpJsonOptions);
                        return;
                    }

                    await context.Response.WriteAsJsonAsync(payload);
                    return;
                }

                var objDump = provider.GetObjectiveLocalesDump(objId!, forceRebuild);
                var found = objDump.Entries.Count > 0;
                var objPayload = new
                {
                    ok = true,
                    found,
                    objectiveId = objId,
                    entryCount = objDump.Entries.Count,
                    entries = objDump.Entries
                };

                context.Response.Headers["Cache-Control"] = "no-store";

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync($"objective-locales_{objId}", objPayload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        objectiveId = objId,
                        entryCount = objDump.Entries.Count
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(objPayload);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/quest-locales failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_quest_locales_failed" });
            }
        });

        // Debug: trace condition locale resolution + raw condition tree presence
        app.MapMethods($"{UiRoot}/api/debug/condition-locale-trace", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var questId = GetStringParam(context, body, "questId", "id");
                var conditionId = GetStringParam(context, body, "conditionId", "cid", "objId", "objectiveId");
                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);
                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);

                if (string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(conditionId))
                {
                    context.Response.StatusCode = 400;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_required_param",
                        hint = "use ?questId=<questId>&conditionId=<conditionId> (also accepts POST JSON body)",
                    });
                    return;
                }

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var trace = provider.GetConditionLocaleTrace(questId!, conditionId!, forceRebuild);

                var payload = new
                {
                    ok = true,
                    trace
                };

                context.Response.Headers["Cache-Control"] = "no-store";

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync($"condition-locale-trace_{questId}_{conditionId}", payload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        questId,
                        conditionId
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/condition-locale-trace failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_condition_locale_trace_failed" });
            }
        });

        // Debug: conditions
        app.MapMethods($"{UiRoot}/api/debug/conditions", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);
                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);
                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var dto = provider.GetOrBuildConditionDiagnostics(forceRebuild);

                var payload = new
                {
                    ok = true,
                    entryCount = dto.ConditionTypes?.Count ?? 0,
                    data = dto
                };

                context.Response.Headers["Cache-Control"] = "no-store";

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync("conditions", payload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        entryCount = payload.entryCount
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/conditions failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_conditions_failed" });
            }
        });

        // Debug: quest min-level anomalies (extracted "Level" condition values outside the expected range).
        app.MapMethods($"{UiRoot}/api/debug/min-levels", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);
                var forceRebuild = GetBoolParam(context, body, "rebuild", defaultValue: false);
                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var dto = provider.GetOrBuildMinLevelDiagnostics(forceRebuild);

                var payload = new
                {
                    ok = true,
                    invalidExtractedCount = dto.InvalidExtractedCount,
                    data = dto
                };

                context.Response.Headers["Cache-Control"] = "no-store";

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync("min-levels", payload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        invalidExtractedCount = payload.invalidExtractedCount
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/min-levels failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_min_levels_failed" });
            }
        });

        // Debug: map identities (canonical)
        app.MapMethods($"{UiRoot}/api/debug/map-zones", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                var mapLocale = context.RequestServices.GetRequiredService<NyxsQuestTracker.Server.Localization.MapLocaleResolver>();

                var maps = NyxsQuestTracker.Core.Maps.MapIdentityRegistry.CanonicalIdsInUiOrder
                    .Select(id => new { mapId = id, name = mapLocale.GetDisplayName(id) })
                    .ToList();

                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = true, maps }, DumpJsonOptions);
            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/map-zones failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_map_zones_failed" }, DumpJsonOptions);
            }
        });

        // Debug: quest tree inspection
        app.MapMethods($"{UiRoot}/api/debug/quest-tree", new[] { "GET", "POST" }, async context =>
        {
            try
            {
                using var body = await TryParseJsonBodyAsync(context);

                var questId = GetStringParam(context, body, "questId", "id");
                if (string.IsNullOrWhiteSpace(questId))
                {
                    context.Response.StatusCode = 400;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "missing_quest_id", hint = "use ?questId=<questId> (or POST JSON body)" });
                    return;
                }

                var includeTree = GetBoolParam(context, body, "tree", defaultValue: false);
                var writeFile = GetBoolParam(context, body, "file", defaultValue: false);

                var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                var dto = provider.BuildQuestTreeDebug(questId!, includeTree);


                var payload = new
                {
                    ok = true,
                    entryCount = dto.LeafCount,
                    data = dto
                };

                context.Response.Headers["Cache-Control"] = "no-store";

                if (writeFile)
                {
                    var filePath = await DebugDumpWriter.WriteJsonAsync($"quest-tree_{questId}", payload, DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        questId,
                        entryCount = dto.LeafCount
                    }, DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload);
	            }
            catch (Exception ex)
            {
                _logger.Error($"[Nyx''s Quest Tracker] /debug/quest-tree failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_quest_tree_failed" });
            }
        });
    }

    private static async Task<JsonDocument?> TryParseJsonBodyAsync(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return null;
        }

        if (context.Request.ContentLength is null || context.Request.ContentLength == 0)
        {
            return null;
        }

        var ct = context.Request.ContentType;
        if (ct is null || !ct.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        context.Request.EnableBuffering();
        try
        {
            var doc = await JsonDocument.ParseAsync(context.Request.Body, new JsonDocumentOptions { AllowTrailingCommas = true });
            context.Request.Body.Position = 0;
            return doc;
        }
        catch
        {
            context.Request.Body.Position = 0;
            return null;
        }
    }

    private static int TryGetCount(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        if (value is System.Collections.ICollection c)
        {
            return c.Count;
        }

        if (value is Array a)
        {
            return a.Length;
        }

        return 0;
    }

    private static string? GetStringParam(HttpContext context, JsonDocument? body, params string[] keys)
    {
        foreach (var key in keys)
        {
            var q = context.Request.Query[key].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(q))
            {
                return q;
            }
        }

        if (body is null)
        {
            return null;
        }

        foreach (var key in keys)
        {
            if (!body.RootElement.TryGetProperty(key, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                var s = value.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return s;
                }
            }
            else if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                var s = value.ToString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return s;
                }
            }
        }

        return null;
    }

    private static bool GetBoolParam(HttpContext context, JsonDocument? body, string key, bool defaultValue)
    {
        var q = context.Request.Query[key].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(q))
        {
            return ParseBool(q, defaultValue);
        }

        if (body is null)
        {
            return defaultValue;
        }

        if (!body.RootElement.TryGetProperty(key, out var value))
        {
            return defaultValue;
        }

        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt32(out var i))
            {
                return i != 0;
            }

            return defaultValue;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return ParseBool(value.GetString(), defaultValue);
        }

        return defaultValue;
    }

    private static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        // Common query/body forms: true/false, 1/0, yes/no, on/off.
        if (bool.TryParse(value, out var b))
        {
            return b;
        }

        if (int.TryParse(value, out var i))
        {
            return i != 0;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "y" or "yes" or "on" => true,
            "n" or "no" or "off" => false,
            _ => defaultValue
        };
    }

    private static IReadOnlyList<string> ParseCommaSeparatedIds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Array.Empty<string>();
        }

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static object? TryFilterRawQuestDb(object? raw, string questId)
    {
        if (raw is null)
        {
            return null;
        }

        // Common case: dictionary keyed by questId
        if (raw is System.Collections.IDictionary dict)
        {
            return dict.Contains(questId) ? dict[questId] : null;
        }

        // Fallback: enumerable list of quest objects (reflect Id/_id/id)
        if (raw is System.Collections.IEnumerable enumerable && raw is not string)
        {
            foreach (var item in enumerable)
            {
                if (item is null) { continue; }
                var id = TryGetIdString(item);
                if (id is not null && id.Equals(questId, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
        }

        return null;
    }

    private static string? TryGetIdString(object item)
    {
        var t = item.GetType();
        foreach (var name in new[] { "Id", "_id", "id" })
        {
            var p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p is not null && p.GetIndexParameters().Length == 0)
            {
                var val = p.GetValue(item);
                if (val is not null) { return val.ToString(); }
            }
        }
        return null;
    }

    private static readonly JsonSerializerOptions DumpJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private static IndexBuildStateSnapshotDto ToIndexBuildStateSnapshot(QuestIndexProvider.IndexBuildStateSnapshot snapshot)
        => new(
            State: snapshot.State,
            StartedUtc: snapshot.StartedUtc,
            CompletedUtc: snapshot.CompletedUtc,
            LastError: snapshot.LastError);

    private sealed record IndexBuildStateSnapshotDto(
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("startedUtc")] string? StartedUtc,
        [property: JsonPropertyName("completedUtc")] string? CompletedUtc,
        [property: JsonPropertyName("lastError")] string? LastError);
}
