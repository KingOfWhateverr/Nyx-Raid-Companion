using System;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Maps;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardIndexEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapMethods(QuestBoardRoutes.UnderRoot("api/index"), new[] { HttpMethods.Get, HttpMethods.Post }, async context =>
        {
            try
            {
                using var body = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);

                var forceRebuild = QuestBoardEndpointUtilities.GetBoolParam(context, body, "rebuild", defaultValue: false);
                var includeUnresolved =
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "unresolved", defaultValue: false) ||
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "includeUnresolved", defaultValue: false) ||
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "includeUnresolvedQuestData", defaultValue: false);
                var writeFile =
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "file", defaultValue: false) ||
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "writeFile", defaultValue: false);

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
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                var tree = provider.GetOrBuildTree(forceRebuild);
                context.Response.Headers["Cache-Control"] = "no-store";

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
                    .Select(id => new { id, data = QuestBoardEndpointUtilities.TryFilterRawQuestDb(rawDb, id) })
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
                    var filePath = await DebugDumpWriter.WriteJsonAsync("index_unresolved", payload, QuestBoardEndpointUtilities.DumpJsonOptions);
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = true,
                        wroteFile = true,
                        filePath,
                        unresolvedObjectiveCount = unresolvedObjectives.Count,
                        unresolvedQuestCount = unresolvedQuestIds.Count
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                await context.Response.WriteAsJsonAsync(payload, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] /api/index failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_failed" });
            }
        });

        app.MapMethods(QuestBoardRoutes.UnderRoot("api/v1/index"), new[] { HttpMethods.Get, HttpMethods.Post }, async context =>
        {
            try
            {
                using var body = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);
                var forceRebuild = QuestBoardEndpointUtilities.GetBoolParam(context, body, "rebuild", defaultValue: false);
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
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                var dto = provider.GetOrBuild(forceRebuild);
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(dto);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] /api/v1/index failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_v1_failed" });
            }
        });

        app.MapGet(QuestBoardRoutes.UnderRoot("api/v1/client/zones"), async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                var catalog = context.RequestServices.GetRequiredService<QuestZoneCatalogService>();

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    snapshot = catalog.GetSnapshot()
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] /api/v1/client/zones GET failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_get_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });

        app.MapPost(QuestBoardRoutes.UnderRoot("api/v1/client/zones"), async context =>
        {
            try
            {
                context.Response.Headers["Cache-Control"] = "no-store";

                using var body = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);
                if (body is null)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        ok = false,
                        error = "missing_body",
                        hint = "POST JSON body with mapId+zones or maps[]"
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                ClientZoneCatalogEnvelopeDto? payload;
                try
                {
                    payload = JsonSerializer.Deserialize<ClientZoneCatalogEnvelopeDto>(body.RootElement.GetRawText(), QuestBoardEndpointUtilities.DumpJsonOptions);
                }
                catch
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_json" }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                if (payload is null)
                {
                    context.Response.StatusCode = 400;
                    await context.Response.WriteAsJsonAsync(new { ok = false, error = "invalid_payload" }, QuestBoardEndpointUtilities.DumpJsonOptions);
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
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                    return;
                }

                var reindex =
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "reindex", defaultValue: true) ||
                    QuestBoardEndpointUtilities.GetBoolParam(context, body, "rebuild", defaultValue: true);

                if (reindex)
                {
                    var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
                    provider.GetOrBuildTree(forceRebuild: true);
                }

                var writeFile = QuestBoardEndpointUtilities.GetBoolParam(context, body, "file", defaultValue: false);
                if (writeFile)
                {
                    await DebugDumpWriter.WriteJsonAsync("client-zone-catalog", new
                    {
                        ok = true,
                        reindexed = reindex,
                        result
                    }, QuestBoardEndpointUtilities.DumpJsonOptions);
                }

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    reindexed = reindex,
                    result
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
            catch (Exception ex)
            {
                logger.Error($"[Nyx''s Quest Tracker] /api/v1/client/zones POST failed: {ex}");
                context.Response.StatusCode = 500;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_post_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
            }
        });
    }
}
