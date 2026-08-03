using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Maps;
using SPTarkov.Server.Core.Models.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardIndexEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapMethods(QuestBoardRoutes.UnderRoot("api/index"), new[] { HttpMethods.Get, HttpMethods.Post }, context => HandleIndexTreeAsync(context, logger));
        app.MapMethods(QuestBoardRoutes.UnderRoot("api/v1/index"), new[] { HttpMethods.Get, HttpMethods.Post }, context => HandleIndexDtoAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/v1/client/zones"), context => HandleClientZonesGetAsync(context, logger));
        app.MapPost(QuestBoardRoutes.UnderRoot("api/v1/client/zones"), context => HandleClientZonesPostAsync(context, logger));
    }

    private static async Task HandleIndexTreeAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/index");
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead))
            {
                return;
            }

            var body = bodyRead.Document;
            var options = ReadIndexTreeRequestOptions(context, body);
            if (await QuestBoardEndpointUtilities.RejectGetMutationAsync(
                    context,
                    options.ForceRebuild || options.WriteFile))
            {
                return;
            }

            perf.Set("forceRebuild", options.ForceRebuild).Set("includeUnresolved", options.IncludeUnresolved).Set("writeFile", options.WriteFile);
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

            if (!await TryEnsureIndexAvailableAsync(context, provider, options.ForceRebuild))
            {
                return;
            }

            var tree = provider.GetOrBuildTree(forceRebuild: false);
            perf.Set("questCount", tree.Stats.QuestCount).Set("objectiveCount", tree.Stats.LeafCount).Set("indexVersion", tree.IndexVersion);
            context.Response.Headers["Cache-Control"] = "no-store";

            if (!options.IncludeUnresolved && !options.WriteFile)
            {
                await context.Response.WriteAsJsonAsync(tree);
                return;
            }

            var payload = BuildUnresolvedIndexPayload(tree, provider.GetRawQuestsFromDb());
            if (options.WriteFile)
            {
                var filePath = await DebugDumpWriter.WriteJsonAsync("index_unresolved", payload.Value, QuestBoardEndpointUtilities.DumpJsonOptions);
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    wroteFile = true,
                    filePath,
                    unresolvedObjectiveCount = payload.UnresolvedObjectiveCount,
                    unresolvedQuestCount = payload.UnresolvedQuestCount
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
                return;
            }

            await context.Response.WriteAsJsonAsync(payload.Value, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/index", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_failed" });
        }
    }

    private static async Task HandleIndexDtoAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/v1/index");
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead))
            {
                return;
            }

            var body = bodyRead.Document;
            var forceRebuild = QuestBoardEndpointUtilities.GetBoolParam(context, body, "rebuild", defaultValue: false);
            if (await QuestBoardEndpointUtilities.RejectGetMutationAsync(context, forceRebuild))
            {
                return;
            }

            perf.Set("forceRebuild", forceRebuild);
            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();

            if (!await TryEnsureIndexAvailableAsync(context, provider, forceRebuild))
            {
                return;
            }

            var dto = provider.GetOrBuild(forceRebuild: false);
            perf.Set("questCount", dto.Stats.QuestCount).Set("objectiveRoots", dto.Stats.ObjectiveRootCount).Set("objectiveLeaves", dto.Stats.ObjectiveLeafCount).Set("indexVersion", dto.IndexVersion);
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/v1/index", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "api_index_v1_failed" });
        }
    }

    private static async Task HandleClientZonesGetAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/v1/client/zones GET", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_get_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleClientZonesPostAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            context.Response.Headers["Cache-Control"] = "no-store";

            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead, bodyRequired: true))
            {
                return;
            }

            var body = bodyRead.Document!;
            if (!TryDeserializeClientZoneCatalog(body, out var payload))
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
                if (!await TryCompleteForcedRebuildAsync(
                        context,
                        provider,
                        trigger: "client_zones",
                        requireBuildAfterCurrent: true))
                {
                    return;
                }

                provider.GetOrBuildTree(forceRebuild: false);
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
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/api/v1/client/zones POST", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "client_zones_post_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static IndexTreeRequestOptions ReadIndexTreeRequestOptions(HttpContext context, JsonDocument? body)
        => new(
            ForceRebuild: QuestBoardEndpointUtilities.GetBoolParam(context, body, "rebuild", defaultValue: false),
            IncludeUnresolved:
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "unresolved", defaultValue: false) ||
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "includeUnresolved", defaultValue: false) ||
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "includeUnresolvedQuestData", defaultValue: false),
            WriteFile:
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "file", defaultValue: false) ||
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "writeFile", defaultValue: false));

    private static async Task<bool> TryEnsureIndexAvailableAsync(HttpContext context, QuestIndexProvider provider, bool forceRebuild)
    {
        if (forceRebuild)
        {
            return await TryCompleteForcedRebuildAsync(
                context,
                provider,
                trigger: "api_index",
                requireBuildAfterCurrent: false);
        }

        if (!provider.IsIndexBuildInProgress || provider.TryGetCached(out _))
        {
            return true;
        }

        context.Response.StatusCode = 503;
        context.Response.Headers["Cache-Control"] = "no-store";
        await context.Response.WriteAsJsonAsync(new
        {
            ok = false,
            error = "index_unavailable_building",
            state = provider.GetIndexBuildStateSnapshot()
        }, QuestBoardEndpointUtilities.DumpJsonOptions);
        return false;
    }

    private static async Task<bool> TryCompleteForcedRebuildAsync(
        HttpContext context,
        QuestIndexProvider provider,
        string trigger,
        bool requireBuildAfterCurrent)
    {
        if (provider.IsIndexBuildInProgress)
        {
            if (!await TryAwaitActiveBuildAsync(context, provider))
            {
                return false;
            }

            if (!requireBuildAfterCurrent)
            {
                return await WriteBuildFailureIfNeededAsync(context, provider);
            }
        }

        var started = provider.TryKickoffRebuildAsync(trigger);
        var work = provider.CurrentBackgroundWork;
        if (!started && provider.IsIndexBuildInProgress)
        {
            if (!await TryAwaitActiveBuildAsync(context, provider))
            {
                return false;
            }
        }
        else if (!await TryAwaitBuildAsync(context, work))
        {
            return false;
        }

        return await WriteBuildFailureIfNeededAsync(context, provider);
    }

    private static async Task<bool> TryAwaitActiveBuildAsync(HttpContext context, QuestIndexProvider provider)
    {
        var current = provider.CurrentBackgroundWork;
        if (!current.IsCompleted && !await TryAwaitBuildAsync(context, current))
        {
            return false;
        }

        try
        {
            while (provider.IsIndexBuildInProgress)
            {
                await Task.Delay(50, context.RequestAborted);
            }

            return true;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return false;
        }
    }

    private static async Task<bool> WriteBuildFailureIfNeededAsync(HttpContext context, QuestIndexProvider provider)
    {
        var state = provider.GetIndexBuildStateSnapshot();
        if (!string.Equals(state.State, QuestIndexRuntimeState.BuildState.Ready.ToString(), StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new
            {
                ok = false,
                error = "index_rebuild_failed",
                state
            }, QuestBoardEndpointUtilities.DumpJsonOptions);
            return false;
        }

        return true;
    }

    private static async Task<bool> TryAwaitBuildAsync(HttpContext context, Task work)
    {
        try
        {
            await work.WaitAsync(context.RequestAborted);
            return true;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            return false;
        }
    }

    private static bool TryDeserializeClientZoneCatalog(JsonDocument body, out ClientZoneCatalogEnvelopeDto? payload)
    {
        try
        {
            payload = JsonSerializer.Deserialize<ClientZoneCatalogEnvelopeDto>(body.RootElement.GetRawText(), QuestBoardEndpointUtilities.DumpJsonOptions);
            return true;
        }
        catch
        {
            payload = null;
            return false;
        }
    }

    private static UnresolvedIndexPayload BuildUnresolvedIndexPayload(QuestTreeIndexResponseDto tree, IReadOnlyList<SptQuest> rawDb)
    {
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

        return new UnresolvedIndexPayload(payload, unresolvedObjectives.Count, unresolvedQuestIds.Count);
    }

    private sealed record IndexTreeRequestOptions(bool ForceRebuild, bool IncludeUnresolved, bool WriteFile);

    private sealed record UnresolvedIndexPayload(object Value, int UnresolvedObjectiveCount, int UnresolvedQuestCount);
}
