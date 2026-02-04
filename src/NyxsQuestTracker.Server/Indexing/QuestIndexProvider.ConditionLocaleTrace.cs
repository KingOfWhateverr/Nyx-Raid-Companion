using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Indexing;

public partial class QuestIndexProvider
{
    /// <summary>
    /// Debug: traces how a condition ID resolves to locale text, and where that ID exists (or does not exist)
    /// in the raw quest condition tree.
    /// </summary>
    internal ConditionLocaleTraceResult GetConditionLocaleTrace(string questId, string conditionId, bool forceRebuild = false)
    {
        if (string.IsNullOrWhiteSpace(questId) || string.IsNullOrWhiteSpace(conditionId))
        {
            return ConditionLocaleTraceResult.Empty;
        }

        var targetQuestId = questId.Trim();
        var targetConditionId = conditionId.Trim();

        // 1) Locale diagnostics + key trace.
        var (dbRoot, filePath, entryCount) = _displayNameResolver.GetGlobalLocaleDiagnostics();
        var attemptedKeys = _displayNameResolver.TraceObjectiveLocaleKeys(targetConditionId)
            .Select(x => new ConditionLocaleKeyAttemptDto(x.Key, x.Resolved, x.Value))
            .ToList();

        var resolved = attemptedKeys.FirstOrDefault(a => a.Resolved)?.Value;

        // 2) Does the built objective tree contain this condition id?
        var tree = GetOrBuildTree(forceRebuild);
        var questInTree = tree.Traders.SelectMany(t => t.Quests)
            .FirstOrDefault(q => string.Equals(q.QuestId, targetQuestId, StringComparison.OrdinalIgnoreCase));

        var objectiveHits = new List<ConditionObjectiveHitDto>();
        if (questInTree is not null)
        {
            foreach (var obj in questInTree.Objectives)
            {
                var hitLeaf = string.Equals(obj.ConditionId, targetConditionId, StringComparison.OrdinalIgnoreCase);
                var hitRoot = !string.IsNullOrWhiteSpace(obj.RootConditionId) &&
                              string.Equals(obj.RootConditionId, targetConditionId, StringComparison.OrdinalIgnoreCase);

                if (hitLeaf || hitRoot)
                {
                    objectiveHits.Add(new ConditionObjectiveHitDto(
                        ObjectiveId: obj.ObjectiveId,
                        ConditionId: obj.ConditionId,
                        RootConditionId: obj.RootConditionId,
                        MatchedField: hitLeaf ? "conditionId" : "rootConditionId",
                        Text: obj.ConditionText));
                }
            }
        }

        // 3) Search raw quest finish conditions for where the id appears.
        var rawMatches = new List<ConditionIdMatchDto>();
        try
        {
            var questsFromDb = _questHelper.GetQuestsFromDb();
            var q = questsFromDb.FirstOrDefault(x => x.Id.ToString().Equals(targetQuestId, StringComparison.OrdinalIgnoreCase));
            if (q is not null)
            {
                var finishConditions = q.Conditions?.AvailableForFinish ?? [];
                for (var i = 0; i < finishConditions.Count; i++)
                {
                    JsonElement root;
                    try { root = SerializeToJsonElement(finishConditions[i]); }
                    catch { continue; }

                    FindIdMatches(root, $"finish[{i}]", targetConditionId, rawMatches, maxMatches: 200);
                }
            }
        }
        catch
        {
            // swallow: debug endpoint must be resilient
        }

        return new ConditionLocaleTraceResult(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            QuestId: targetQuestId,
            ConditionId: targetConditionId,
            LocaleDbRoot: dbRoot,
            LocaleFilePath: filePath,
            LocaleEntryCount: entryCount,
            LocaleAttempts: attemptedKeys,
            ResolvedText: resolved,
            ObjectiveHits: objectiveHits,
            RawConditionMatches: rawMatches);
    }

    private static void FindIdMatches(JsonElement node, string path, string target, List<ConditionIdMatchDto> matches, int maxMatches)
    {
        if (matches.Count >= maxMatches)
            return;

        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in node.EnumerateObject())
                {
                    if (matches.Count >= maxMatches)
                        return;

                    var childPath = $"{path}.{prop.Name}";

                    if (prop.Value.ValueKind == JsonValueKind.String)
                    {
                        var val = prop.Value.GetString();
                        if (!string.IsNullOrWhiteSpace(val) && string.Equals(val, target, StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add(new ConditionIdMatchDto(childPath, prop.Name, val));
                            if (matches.Count >= maxMatches)
                                return;
                        }
                    }

                    FindIdMatches(prop.Value, childPath, target, matches, maxMatches);
                }
                break;

            case JsonValueKind.Array:
                var idx = 0;
                foreach (var item in node.EnumerateArray())
                {
                    if (matches.Count >= maxMatches)
                        return;

                    FindIdMatches(item, $"{path}[{idx}]", target, matches, maxMatches);
                    idx++;
                }
                break;
        }
    }

    /// <summary>Debug payload describing how a condition id resolves to locale text.</summary>
    /// <param name="GeneratedAtUtc">Timestamp when this trace was generated (UTC, ISO 8601).</param>
    /// <param name="QuestId">Quest identifier provided by the caller.</param>
    /// <param name="ConditionId">Condition identifier provided by the caller.</param>
    /// <param name="LocaleDbRoot">Resolved locale DB root directory, when available.</param>
    /// <param name="LocaleFilePath">Resolved locale file path, when available.</param>
    /// <param name="LocaleEntryCount">Number of locale entries loaded.</param>
    /// <param name="LocaleAttempts">Attempted locale keys and results.</param>
    /// <param name="ResolvedText">Resolved locale value when found.</param>
    /// <param name="ObjectiveHits">Objective hits in the built tree that reference this condition id.</param>
    /// <param name="RawConditionMatches">Raw JSON matches found in the source quest conditions.</param>
    public sealed record ConditionLocaleTraceResult(
        string GeneratedAtUtc,
        string QuestId,
        string ConditionId,
        string? LocaleDbRoot,
        string? LocaleFilePath,
        int LocaleEntryCount,
        IReadOnlyList<ConditionLocaleKeyAttemptDto> LocaleAttempts,
        string? ResolvedText,
        IReadOnlyList<ConditionObjectiveHitDto> ObjectiveHits,
        IReadOnlyList<ConditionIdMatchDto> RawConditionMatches)
    {
        /// <summary>Empty trace result used when inputs are invalid.</summary>
        public static ConditionLocaleTraceResult Empty => new(
            GeneratedAtUtc: DateTime.UtcNow.ToString("O"),
            QuestId: "",
            ConditionId: "",
            LocaleDbRoot: null,
            LocaleFilePath: null,
            LocaleEntryCount: 0,
            LocaleAttempts: Array.Empty<ConditionLocaleKeyAttemptDto>(),
            ResolvedText: null,
            ObjectiveHits: Array.Empty<ConditionObjectiveHitDto>(),
            RawConditionMatches: Array.Empty<ConditionIdMatchDto>());
    }

    /// <summary>Represents a single attempted locale key resolution.</summary>
    /// <param name="Key">Locale key that was tried.</param>
    /// <param name="Resolved">True when the key was found.</param>
    /// <param name="Value">Resolved value when found.</param>
    public sealed record ConditionLocaleKeyAttemptDto(string Key, bool Resolved, string? Value);

    /// <summary>Represents one raw JSON field match for a condition id.</summary>
    /// <param name="Path">Structural JSON path to the field.</param>
    /// <param name="Field">Field/property name.</param>
    /// <param name="Value">Matched value.</param>
    public sealed record ConditionIdMatchDto(string Path, string Field, string? Value);

    /// <summary>Represents a hit in the built objective tree.</summary>
    /// <param name="ObjectiveId">Stable objective identifier.</param>
    /// <param name="ConditionId">Leaf condition id.</param>
    /// <param name="RootConditionId">Root condition id when available.</param>
    /// <param name="MatchedField">Which field matched (conditionId or rootConditionId).</param>
    /// <param name="Text">Resolved objective text when available.</param>
    public sealed record ConditionObjectiveHitDto(string ObjectiveId, string ConditionId, string? RootConditionId, string MatchedField, string? Text);
}
