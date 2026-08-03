using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardDebugEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapMethods(QuestBoardRoutes.UnderRoot("debug/raw-quest-db"), new[] { HttpMethods.Get, HttpMethods.Post }, context => HandleRawQuestDbAsync(context, logger));
        app.MapMethods(QuestBoardRoutes.UnderRoot("debug/location-hints"), new[] { HttpMethods.Get, HttpMethods.Post }, context => HandleLocationHintsAsync(context, logger));
    }

    private static async Task HandleRawQuestDbAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead))
            {
                return;
            }

            var body = bodyRead.Document;

            var idParam = QuestBoardEndpointUtilities.GetStringParam(context, body, "ids", "questIds", "questId", "id");
            var questIds = QuestBoardEndpointUtilities.ParseCommaSeparatedIds(idParam);
            var writeFile =
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "file", defaultValue: false) ||
                QuestBoardEndpointUtilities.GetBoolParam(context, body, "writeFile", defaultValue: false);
            if (await QuestBoardEndpointUtilities.RejectGetMutationAsync(context, writeFile))
            {
                return;
            }

            if (questIds.Count == 0)
            {
                context.Response.StatusCode = 400;
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = false,
                    error = "missing_quest_ids",
                    hint = "use ?ids=<id1,id2> (also accepts POST JSON body)"
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
                return;
            }

            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
            var jsonUtil = context.RequestServices.GetRequiredService<JsonUtil>();
            var rawDb = provider.GetRawQuestsFromDb();
            var questIndex = BuildRawQuestIndex(rawDb);
            var result = CollectRawQuestDb(questIds, questIndex, jsonUtil);

            context.Response.Headers["Cache-Control"] = "no-store";

            if (writeFile)
            {
                var filePath = await DebugDumpWriter.WriteJsonAsync("raw-quest-db", new
                {
                    ok = true,
                    requestedCount = questIds.Count,
                    foundCount = result.Found.Count,
                    missing = result.Missing,
                    quests = result.Found
                }, QuestBoardEndpointUtilities.DumpJsonOptions);

                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    wroteFile = true,
                    filePath,
                    requestedCount = questIds.Count,
                    foundCount = result.Found.Count,
                    missingCount = result.Missing.Count
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
                return;
            }

            await context.Response.WriteAsJsonAsync(new
            {
                ok = true,
                requestedCount = questIds.Count,
                foundCount = result.Found.Count,
                missing = result.Missing,
                quests = result.Found
            }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/debug/raw-quest-db", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "debug_raw_quest_db_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleLocationHintsAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        try
        {
            using var bodyRead = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
            if (await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, bodyRead))
            {
                return;
            }

            var body = bodyRead.Document;
            var writeFile = QuestBoardEndpointUtilities.GetBoolParam(context, body, "file", defaultValue: false) ||
                            QuestBoardEndpointUtilities.GetBoolParam(context, body, "writeFile", defaultValue: false);
            if (await QuestBoardEndpointUtilities.RejectGetMutationAsync(context, writeFile))
            {
                return;
            }

            var provider = context.RequestServices.GetRequiredService<QuestIndexProvider>();
            var mapLocale = context.RequestServices.GetRequiredService<MapLocaleResolver>();
            var index = provider.GetOrBuild(forceRebuild: false);

            var rows = BuildLocationHintRows(index, mapLocale);
            var groupedByMap = rows
                .Where(r => !string.IsNullOrWhiteSpace(r.MapId))
                .GroupBy(r => r.MapId!, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => MapIdentityRegistry.GetUiOrderIndex(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    mapId = g.Key,
                    mapName = mapLocale.GetDisplayName(g.Key),
                    hints = g.Select(ToLocationHintDto).ToList()
                })
                .ToList();

            var unresolved = rows
                .Where(r => string.IsNullOrWhiteSpace(r.MapId))
                .Select(ToLocationHintDto)
                .ToList();

            var payload = new
            {
                ok = true,
                generatedAtUtc = DateTime.UtcNow.ToString("O"),
                entryCount = rows.Count,
                categorizedMapCount = groupedByMap.Count,
                unresolvedCount = unresolved.Count,
                maps = groupedByMap,
                unresolved
            };

            context.Response.Headers["Cache-Control"] = "no-store";

            if (writeFile)
            {
                var filePath = await DebugDumpWriter.WriteJsonAsync("location-hints", payload, QuestBoardEndpointUtilities.DumpJsonOptions);
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = true,
                    wroteFile = true,
                    filePath,
                    entryCount = rows.Count,
                    categorizedMapCount = groupedByMap.Count,
                    unresolvedCount = unresolved.Count
                }, QuestBoardEndpointUtilities.DumpJsonOptions);
                return;
            }

            await context.Response.WriteAsJsonAsync(payload, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
        catch (Exception ex)
        {
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "/debug/location-hints", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "location_hints_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static Dictionary<string, SptQuest> BuildRawQuestIndex(IReadOnlyList<SptQuest> rawDb)
        => rawDb
            .Select(q => new { Quest = q, Id = q.Id.ToString() ?? string.Empty })
            .Where(x => !string.IsNullOrWhiteSpace(x.Id))
            .ToDictionary(x => x.Id, x => x.Quest, StringComparer.OrdinalIgnoreCase);

    private static RawQuestDbResult CollectRawQuestDb(IReadOnlyList<string> questIds, IReadOnlyDictionary<string, SptQuest> questIndex, JsonUtil jsonUtil)
    {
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

        return new RawQuestDbResult(found, missing);
    }

    private static List<LocationHintRow> BuildLocationHintRows(QuestIndexResponseDto index, MapLocaleResolver mapLocale)
    {
        var rows = new List<LocationHintRow>();

        foreach (var quest in index.Quests)
        {
            foreach (var objective in quest.Objectives)
            {
                foreach (var leaf in objective.Leaves)
                {
                    rows.Add(ToLocationHintRow(quest.QuestId, leaf, mapLocale));
                }
            }

            foreach (var objective in quest.FailObjectives)
            {
                foreach (var leaf in objective.Leaves)
                {
                    rows.Add(ToLocationHintRow(quest.QuestId, leaf, mapLocale));
                }
            }
        }

        return rows;
    }

    private static LocationHintRow ToLocationHintRow(string questId, QuestIndexObjectiveLeafDto leaf, MapLocaleResolver mapLocale)
    {
        var hints = ParseMapHints(leaf.ObjectiveText, mapLocale);

        var questItemTpls = leaf.RequiredItems?
            .Where(r => r.IsQuestItem == true)
            .SelectMany(r => r.TargetItemTpls)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new LocationHintRow(
            QuestId: questId,
            ConditionId: leaf.ConditionId,
            ObjectiveId: leaf.ObjectiveId,
            ConditionType: leaf.ConditionType,
            LocaleTextEn: leaf.ObjectiveText,
            ZoneId: leaf.ZoneId,
            ExitName: leaf.ExitName,
            Target: leaf.Target,
            QuestItemTpls: questItemTpls,
            HintMaps: hints,
            MapId: hints.Count == 1 ? hints[0] : null);
    }

    private static List<string> ParseMapHints(string? text, MapLocaleResolver mapLocale)
    {
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source = (text ?? string.Empty).Trim();
        if (source.Length == 0)
        {
            return new List<string>();
        }

        foreach (var mapId in MapIdentityRegistry.CanonicalIdsInUiOrder)
        {
            if (ContainsBoundedToken(source, mapId) ||
                ContainsBoundedToken(source, mapLocale.GetDisplayName(mapId)))
            {
                matches.Add(mapId);
            }
        }

        foreach (var alias in MapIdentityRegistry.AliasToCanonicalId)
        {
            if (ContainsBoundedToken(source, alias.Key))
            {
                matches.Add(alias.Value);
            }
        }

        return matches
            .OrderBy(id => MapIdentityRegistry.GetUiOrderIndex(id))
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool ContainsBoundedToken(string source, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var idx = 0;
        while (true)
        {
            idx = source.IndexOf(token, idx, StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
            {
                return false;
            }

            var leftOk = idx == 0 || !char.IsLetterOrDigit(source[idx - 1]);
            var rightIndex = idx + token.Length;
            var rightOk = rightIndex >= source.Length || !char.IsLetterOrDigit(source[rightIndex]);
            if (leftOk && rightOk)
            {
                return true;
            }

            idx++;
        }
    }

    private static object ToLocationHintDto(LocationHintRow row) => new
    {
        questId = row.QuestId,
        conditionId = row.ConditionId,
        objectiveId = row.ObjectiveId,
        conditionType = row.ConditionType,
        localeTextEn = row.LocaleTextEn,
        zoneId = row.ZoneId,
        exitName = row.ExitName,
        target = row.Target,
        questItemTpls = row.QuestItemTpls,
        hintMaps = row.HintMaps,
        mapId = row.MapId
    };

    private sealed record RawQuestDbResult(
        IReadOnlyDictionary<string, JsonElement> Found,
        IReadOnlyList<string> Missing);

    private sealed record LocationHintRow(
        string QuestId,
        string ConditionId,
        string ObjectiveId,
        string? ConditionType,
        string? LocaleTextEn,
        string? ZoneId,
        string? ExitName,
        string? Target,
        IReadOnlyList<string>? QuestItemTpls,
        IReadOnlyList<string> HintMaps,
        string? MapId);
}
