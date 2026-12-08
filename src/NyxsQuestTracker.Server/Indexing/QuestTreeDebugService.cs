using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace NyxsQuestTracker.Server.Indexing;

[Injectable(InjectionType.Singleton)]
public sealed class QuestTreeDebugService
{
    private readonly QuestHelper _questHelper;
    private readonly JsonUtil _jsonUtil;
    private readonly SptDisplayNameResolver _displayNameResolver;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestTreeDebugService(
        QuestHelper questHelper,
        JsonUtil jsonUtil,
        SptDisplayNameResolver displayNameResolver,
        ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _questHelper = questHelper;
        _jsonUtil = jsonUtil;
        _displayNameResolver = displayNameResolver;
        _logger = logger;
    }

    public QuestTreeDebugDto? TryGetQuestTreeDebug(string questId, bool includeTree = false)
    {
        try
        {
            var questsFromDb = _questHelper.GetQuestsFromDb();
            var quest = questsFromDb.FirstOrDefault(q => q.Id.ToString().Equals(questId, StringComparison.OrdinalIgnoreCase));
            if (quest is null)
            {
                return null;
            }

            var name = quest.Name ?? QuestIndexBuilder.TryGetLegacyQuestName(quest);
            var questName = _displayNameResolver.QuestNameOrId(questId, name);

            var finishConditions = quest.Conditions?.AvailableForFinish ?? [];
            var roots = new List<JsonElement>(finishConditions.Count);
            foreach (var condition in finishConditions)
            {
                try
                {
                    roots.Add(SerializeToJsonElement(condition));
                }
                catch
                {
                    // Ignore malformed roots in debug output so one bad node does not hide the rest.
                }
            }

            var leaves = new List<QuestTreeDebugNodeDto>(256);
            var nodeCount = 0;

            for (var rootIndex = 0; rootIndex < roots.Count; rootIndex++)
            {
                WalkConditionNode(roots[rootIndex], $"root[{rootIndex}]", 0, leaves, ref nodeCount);
            }

            return new QuestTreeDebugDto(
                GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
                QuestId: questId,
                QuestName: questName,
                RootsCount: roots.Count,
                NodeCount: nodeCount,
                LeafCount: leaves.Count,
                Leaves: leaves,
                Roots: includeTree ? roots : null);
        }
        catch (Exception ex)
        {
            _logger.Error($"[Nyx''s Quest Tracker] TryGetQuestTreeDebug failed for quest {questId}: {ex}");
            return null;
        }
    }

    private JsonElement SerializeToJsonElement(object value)
    {
        var json = _jsonUtil.Serialize(value) ?? "null";
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static void WalkConditionNode(
        JsonElement node,
        string path,
        int depth,
        List<QuestTreeDebugNodeDto> leaves,
        ref int nodeCount)
    {
        nodeCount++;

        string? conditionType = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("conditionType", out var ct) && ct.ValueKind == JsonValueKind.String)
        {
            conditionType = ct.GetString();
        }

        string? id = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String)
        {
            id = idElement.GetString();
        }

        string? mongoId = null;
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("_id", out var mongoIdElement) && mongoIdElement.ValueKind == JsonValueKind.String)
        {
            mongoId = mongoIdElement.GetString();
        }

        var keys = new List<string>();
        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in node.EnumerateObject())
            {
                keys.Add(property.Name);
            }

            keys.Sort(StringComparer.OrdinalIgnoreCase);
        }

        if (node.ValueKind == JsonValueKind.Object
            && node.TryGetProperty("conditions", out var children)
            && children.ValueKind == JsonValueKind.Array)
        {
            var childIndex = 0;
            foreach (var child in children.EnumerateArray())
            {
                WalkConditionNode(child, $"{path}.conditions[{childIndex}]", depth + 1, leaves, ref nodeCount);
                childIndex++;
            }

            return;
        }

        var resolvedId = id ?? mongoId ?? "<missing-id>";
        var idSource = id is not null ? "id" : mongoId is not null ? "_id" : "missing";

        leaves.Add(new QuestTreeDebugNodeDto(path, depth, conditionType ?? "<missing-conditionType>", id, mongoId, resolvedId, idSource, keys, Array.Empty<string>(), 0, true));
    }
}
