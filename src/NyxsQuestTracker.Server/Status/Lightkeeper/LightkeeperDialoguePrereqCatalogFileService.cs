using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status.Lightkeeper;

[Injectable]
public sealed class LightkeeperDialoguePrereqCatalogFileService
{
    private const string RuntimeFileName = "lightkeeper-dialogue-prereqs.json";
    private const string MasterFileRelativePath = "Assets/lightkeeper-dialogue-prereqs.master.json";

    private enum RuntimeFileProvisioning
    {
        Existing = 0,
        CopiedFromMaster = 1,
        GeneratedFromDialogue = 2,
        CreatedEmpty = 3
    }

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    private LightkeeperDialoguePrereqCatalogFileDto _catalog = new();

    public LightkeeperDialoguePrereqCatalogFileService(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public void LoadOrCreate()
{
    lock (_gate)
    {
        _ = EnsureRuntimeFileExists();

        _catalog = LoadUnsafe();

        // If the runtime file is missing/blank, or the shipped master is intentionally empty,
        // try to generate from the current SPT DB.
        if (IsEmptyUnsafe(_catalog))
        {
            var generated = TryGenerateFromDialogueUnsafe();
            if (generated is not null && !IsEmptyUnsafe(generated))
            {
                PersistUnsafe(GetRuntimePath(), generated);
                _catalog = generated;
            }
        }
    }
}


    public IReadOnlyList<QuestLinkDto> GetDialoguePrereqLinks(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return Array.Empty<QuestLinkDto>();
        }

        var id = questId.Trim();
        if (id.Length == 0)
        {
            return Array.Empty<QuestLinkDto>();
        }

        lock (_gate)
        {
            return _catalog.LinksByQuestId.TryGetValue(id, out var links)
                ? links.ToList()
                : Array.Empty<QuestLinkDto>();
        }
    }

    public LightkeeperDialoguePrereqCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return Clone(_catalog);
        }
    }

    private static bool IsEmptyUnsafe(LightkeeperDialoguePrereqCatalogFileDto dto)
    {
        if (dto.LinksByQuestId.Count == 0)
        {
            return true;
        }

        // Treat a catalog with only empty arrays as effectively empty so we can regenerate.
        foreach (var kvp in dto.LinksByQuestId)
        {
            if (kvp.Value is not null && kvp.Value.Count > 0)
            {
                return false;
            }
        }

        return true;
    }

    private RuntimeFileProvisioning EnsureRuntimeFileExists()
    {
        var runtimePath = GetRuntimePath();
        if (File.Exists(runtimePath))
        {
            return RuntimeFileProvisioning.Existing;
        }

        var masterPath = GetMasterPath();
        var dataDir = ModPathResolver.EnsureDataDirectory();

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: p =>
            {
                var generated = TryGenerateFromDialogueUnsafe();
                if (generated is null)
                {
                    return false;
                }

                PersistUnsafe(p, generated);
                _logger.Info($"[Nyx''s Quest Tracker] Generated '{RuntimeFileName}' from SPT Lightkeeper dialogue.json.");
                return true;
            },
            createEmpty: p =>
            {
                PersistUnsafe(p, new LightkeeperDialoguePrereqCatalogFileDto());
                _logger.Warning($"[Nyx''s Quest Tracker] Created empty '{RuntimeFileName}' (no master file and Lightkeeper dialogue.json missing or unreadable).");
            });

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            _logger.Info($"[Nyx''s Quest Tracker] Created '{RuntimeFileName}' from shipped master.");
            return RuntimeFileProvisioning.CopiedFromMaster;
        }

        if (result == CatalogFileProvisioner.Result.Generated)
        {
            return RuntimeFileProvisioning.GeneratedFromDialogue;
        }

        if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            return RuntimeFileProvisioning.CreatedEmpty;
        }

        return RuntimeFileProvisioning.Existing;
    }

    private static string GetRuntimePath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, RuntimeFileName);
    }

    private static string GetMasterPath()
    {
        var asmDir = ModPathResolver.GetAssemblyDirectory();
        return Path.Combine(asmDir, MasterFileRelativePath);
    }

    private LightkeeperDialoguePrereqCatalogFileDto LoadUnsafe()
    {
        var runtimePath = GetRuntimePath();

        try
        {
            var json = File.ReadAllText(runtimePath);
            var dto = JsonSerializer.Deserialize<LightkeeperDialoguePrereqCatalogFileDto>(json, s_json)
                      ?? new LightkeeperDialoguePrereqCatalogFileDto();

            return Normalize(dto);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Failed to read '{RuntimeFileName}' (using empty catalog): {ex.Message}");
            return new LightkeeperDialoguePrereqCatalogFileDto();
        }
    }

    private static void PersistUnsafe(string runtimePath, LightkeeperDialoguePrereqCatalogFileDto dto)
    {
        var normalized = Normalize(dto);
        var json = JsonSerializer.Serialize(normalized, s_json);
        File.WriteAllText(runtimePath, json);
    }

    private static LightkeeperDialoguePrereqCatalogFileDto Normalize(LightkeeperDialoguePrereqCatalogFileDto dto)
    {
        var normalized = new LightkeeperDialoguePrereqCatalogFileDto
        {
            Version = dto.Version,
            LinksByQuestId = new Dictionary<string, List<QuestLinkDto>>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var kvp in dto.LinksByQuestId)
        {
            if (string.IsNullOrWhiteSpace(kvp.Key))
            {
                continue;
            }

            var targetQuestId = kvp.Key.Trim();
            if (targetQuestId.Length == 0)
            {
                continue;
            }

            var links = kvp.Value ?? new List<QuestLinkDto>();
            var dedup = new Dictionary<string, QuestLinkDto>(StringComparer.OrdinalIgnoreCase);

            foreach (var l in links)
            {
                if (string.IsNullOrWhiteSpace(l.TargetQuestId))
                {
                    continue;
                }

                var src = l.TargetQuestId.Trim();
                if (src.Length == 0)
                {
                    continue;
                }

                if (string.Equals(src, targetQuestId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var statuses = l.TargetStatuses is null ? null : l.TargetStatuses.Where(x => x >= 0).Distinct().OrderBy(x => x).ToList();
                var key = $"{src}|{(statuses is null ? "" : string.Join(",", statuses))}";

                dedup[key] = new QuestLinkDto(QuestLinkKinds.DialoguePrerequisite, src, statuses);
            }

            normalized.LinksByQuestId[targetQuestId] = dedup.Values
                .OrderBy(x => x.TargetQuestId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.TargetStatuses is null ? 0 : x.TargetStatuses.Count)
                .ThenBy(x => x.TargetStatuses is null ? "" : string.Join(",", x.TargetStatuses), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return normalized;
    }

    private static LightkeeperDialoguePrereqCatalogFileDto Clone(LightkeeperDialoguePrereqCatalogFileDto dto)
    {
        var clone = new LightkeeperDialoguePrereqCatalogFileDto
        {
            Version = dto.Version,
            LinksByQuestId = new Dictionary<string, List<QuestLinkDto>>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var kvp in dto.LinksByQuestId)
        {
            clone.LinksByQuestId[kvp.Key] = kvp.Value.Select(x =>
                new QuestLinkDto(x.Kind, x.TargetQuestId, x.TargetStatuses is null ? null : x.TargetStatuses.ToList())
            ).ToList();
        }

        return clone;
    }

    private LightkeeperDialoguePrereqCatalogFileDto? TryGenerateFromDialogueUnsafe()
    {
        var dialoguePath = SptLightkeeperDialogueLocator.TryFindLightkeeperDialogueJsonPath(out var probedDatabaseRoots, out var lightkeeperTraderId);
        if (string.IsNullOrWhiteSpace(dialoguePath) || !File.Exists(dialoguePath))
        {
            var preview = probedDatabaseRoots.Count == 0
                ? "<none>"
                : string.Join(" | ", probedDatabaseRoots.Take(6)) + (probedDatabaseRoots.Count > 6 ? " | ..." : string.Empty);

            _logger.Warning($"[Nyx''s Quest Tracker] Lightkeeper dialogue.json not found; cannot generate dialogue prereqs. Probed DB roots: {preview}");
            return null;
        }

        try
        {
            using var fs = File.OpenRead(dialoguePath);
            using var doc = JsonDocument.Parse(fs);

            var root = doc.RootElement;

            // If we loaded templates/dialogue.json, isolate the Lightkeeper subtree by trader id.
            // This prevents extracting edges from other traders.
            if (!string.IsNullOrWhiteSpace(lightkeeperTraderId) && root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty(lightkeeperTraderId!, out var traderRoot))
                {
                    root = traderRoot;
                }
            }

            // Pass A: variable state -> quest provenance (best-effort).
            // Lightkeeper dialogue is often gated by a Dialogue-scoped variable; the "ordering" between quests is
            // implicitly encoded by: "quest X" transitions the dialogue variable to value N, and "quest Y" is
            // offered when the dialogue variable equals N.
            var varValueSources = new Dictionary<(string VarId, int Value), HashSet<string>>(new VarValueKeyComparer());

            foreach (var node in EnumerateObjects(root))
            {
                if (!TryGetActions(node, out var actions))
                {
                    continue;
                }

                var setVars = actions.Where(a => IsActionType(a, "SetVariable")).ToList();
                if (setVars.Count == 0)
                {
                    continue;
                }

                var triggers = ExtractTriggersForContainer(node);

                // Identify quests directly mutated by this node.
                var actionQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in actions)
                {
                    if (!IsActionType(a, "AcceptQuest") && !IsActionType(a, "FinishQuest") && !IsActionType(a, "HandoverItem"))
                    {
                        continue;
                    }

                    if (a.TryGetStringIgnoreCase("questId", out var aqid) || a.TryGetStringIgnoreCase("QuestId", out aqid))
                    {
                        if (!string.IsNullOrWhiteSpace(aqid))
                        {
                            actionQuestIds.Add(aqid.Trim());
                        }
                    }
                }

                // Best-effort provenance sources for a (varId,value) state:
                //   A) Prefer quests directly mutated by this node (Accept/Finish/Handover).
                //   B) Otherwise, fall back to any other quest ids referenced in triggers (excluding self attribution).
                var triggerQuestIds = triggers.AllReferencedQuestIds
                    .Where(q => !actionQuestIds.Contains(q))
                    .ToList();

                var provenance = actionQuestIds.Count > 0
                    ? actionQuestIds.ToList()
                    : triggerQuestIds;

                if (provenance.Count == 0)
                {
                    continue;
                }

                foreach (var sv in setVars)
                {
                    if (!sv.TryGetStringIgnoreCase("variableId", out var varId) &&
                        !sv.TryGetStringIgnoreCase("VariableName", out varId))
                    {
                        continue;
                    }

                    if (!TryGetIntIgnoreCase(sv, "value", out var value) &&
                        !TryGetIntIgnoreCase(sv, "Value", out value))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(varId))
                    {
                        continue;
                    }

                    var key = (VarId: varId.Trim(), Value: value);
                    if (!varValueSources.TryGetValue(key, out var srcs))
                    {
                        srcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        varValueSources[key] = srcs;
                    }

                    foreach (var q in provenance)
                    {
                        srcs.Add(q);
                    }
                }
            }

            // Pass B: links for AcceptQuest/FinishQuest lines.
            var linksByQuestId = new Dictionary<string, List<QuestLinkDto>>(StringComparer.OrdinalIgnoreCase);

            var offerActionCount = 0;
            var offerWithAnyLinkCount = 0;
            var variableConstraintCount = 0;
            var variableConstraintMissCount = 0;
            var questStatusConstraintCount = 0;
            var questConditionConstraintCount = 0;

            foreach (var node in EnumerateObjects(root))
            {
                if (!TryGetActions(node, out var actions))
                {
                    continue;
                }

                var offerActions = actions.Where(a => IsActionType(a, "AcceptQuest") || IsActionType(a, "FinishQuest") || IsActionType(a, "HandoverItem")).ToList();
                if (offerActions.Count == 0)
                {
                    continue;
                }

                offerActionCount += offerActions.Count;

                var triggers = ExtractTriggersForContainer(node);

                // For each offered/finished quest, emit dialogue prereq edges based on triggers.
                foreach (var action in offerActions)
                {
                    if (!action.TryGetStringIgnoreCase("questId", out var targetQuestId) &&
                        !action.TryGetStringIgnoreCase("QuestId", out targetQuestId))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(targetQuestId))
                    {
                        continue;
                    }

                    var target = targetQuestId.Trim();

                    var list = new List<QuestLinkDto>();

                    // Direct QuestStatus triggers become edges.
                    foreach (var qs in triggers.QuestStatus)
                    {
                        questStatusConstraintCount++;
                        if (string.IsNullOrWhiteSpace(qs.QuestId))
                        {
                            continue;
                        }

                        if (string.Equals(qs.QuestId, target, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        list.Add(new QuestLinkDto(QuestLinkKinds.DialoguePrerequisite, qs.QuestId, qs.Statuses));
                    }

                    foreach (var qc in triggers.QuestConditionStatusQuestIds)
                    {
                        questConditionConstraintCount++;
                        if (string.IsNullOrWhiteSpace(qc))
                        {
                            continue;
                        }

                        if (string.Equals(qc, target, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        list.Add(new QuestLinkDto(QuestLinkKinds.DialoguePrerequisite, qc));
                    }

                    // VariableValue triggers become edges through (varId,value) provenance.
                    // Only treat equality checks as a "must be in state N" gate.
                    foreach (var vv in triggers.VariableValue)
                    {
                        variableConstraintCount++;
                        if (!string.Equals(vv.Operator, "==", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(vv.Operator, "=", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var key = (VarId: vv.VariableId, Value: vv.Value);
                        if (!varValueSources.TryGetValue(key, out var srcs))
                        {
                            variableConstraintMissCount++;
                            continue;
                        }

                        foreach (var srcQuest in srcs.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        {
                            if (string.Equals(srcQuest, target, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            list.Add(new QuestLinkDto(QuestLinkKinds.DialoguePrerequisite, srcQuest));
                        }
                    }

                    // Only persist targets that actually gained at least one edge.
                    if (list.Count > 0)
                    {
                        offerWithAnyLinkCount++;
                        linksByQuestId[target] = list;
                    }
                }
            }

            var totalVarValueSourceKeys = varValueSources.Count;
            var totalVarValueSourceLinks = varValueSources.Values.Sum(x => x.Count);
            _logger.Info($"[Nyx''s Quest Tracker] Lightkeeper dialogue prereq extraction: offerActions={offerActionCount}, targetsWithLinks={offerWithAnyLinkCount}, varValueSources={totalVarValueSourceKeys} keys/{totalVarValueSourceLinks} links, triggerQuestStatusRefs={questStatusConstraintCount}, triggerQuestCondRefs={questConditionConstraintCount}, triggerVarValueRefs={variableConstraintCount} (missingSources={variableConstraintMissCount}).");

            if (linksByQuestId.Count == 0)
            {
                _logger.Warning("[Nyx''s Quest Tracker] Lightkeeper dialogue prereq extraction produced no quest-to-quest links. This usually means dialogue gating is driven by variables whose source cannot be attributed to quests (no SetVariable lines gated by other quest ids, or variable gates reference states not produced by quest-related transitions).");
            }

            var dto = new LightkeeperDialoguePrereqCatalogFileDto
            {
                LinksByQuestId = linksByQuestId
            };

            return Normalize(dto);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Failed to parse Lightkeeper dialogue.json (dialogue prereqs disabled): {ex.Message}");
            return null;
        }
    }

    private static IEnumerable<JsonElement> EnumerateObjects(JsonElement root)
    {
        var stack = new Stack<JsonElement>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var el = stack.Pop();

            if (el.ValueKind == JsonValueKind.Object)
            {
                yield return el;

                foreach (var prop in el.EnumerateObject())
                {
                    stack.Push(prop.Value);
                }
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in el.EnumerateArray())
                {
                    stack.Push(child);
                }
            }
        }
    }

    private static bool TryGetActions(JsonElement container, out List<JsonElement> actions)
    {
        actions = new List<JsonElement>();

        if (container.TryGetPropertyIgnoreCase("actions", out var a) && a.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in a.EnumerateArray())
            {
                if (x.ValueKind == JsonValueKind.Object)
                    actions.Add(x);
            }
            return actions.Count > 0;
        }

        if (container.TryGetPropertyIgnoreCase("Actions", out a) && a.ValueKind == JsonValueKind.Array)
        {
            foreach (var x in a.EnumerateArray())
            {
                if (x.ValueKind == JsonValueKind.Object)
                    actions.Add(x);
            }
            return actions.Count > 0;
        }

        return false;
    }

    private static bool IsActionType(JsonElement action, string actionType)
    {
        if (action.TryGetStringIgnoreCase("type", out var t) && string.Equals(t, actionType, StringComparison.OrdinalIgnoreCase))
            return true;

        if (action.TryGetStringIgnoreCase("actionType", out t) && string.Equals(t, actionType, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private sealed class VarValueKeyComparer : IEqualityComparer<(string VarId, int Value)>
    {
        public bool Equals((string VarId, int Value) x, (string VarId, int Value) y)
        {
            return x.Value == y.Value && string.Equals(x.VarId, y.VarId, StringComparison.OrdinalIgnoreCase);
        }

        public int GetHashCode((string VarId, int Value) obj)
        {
            var h1 = StringComparer.OrdinalIgnoreCase.GetHashCode(obj.VarId ?? string.Empty);
            var h2 = obj.Value.GetHashCode();
            return HashCode.Combine(h1, h2);
        }
    }

    private sealed record VariableValueConstraint(string VariableId, string Operator, int Value);

    private sealed record TriggerExtract(
        List<(string QuestId, IReadOnlyList<int>? Statuses)> QuestStatus,
        HashSet<string> QuestStatusQuestIds,
        HashSet<string> QuestConditionStatusQuestIds,
        HashSet<string> AllReferencedQuestIds,
        List<VariableValueConstraint> VariableValue
    );

    private static TriggerExtract ExtractTriggersForContainer(JsonElement container)
    {
        var questStatus = new List<(string QuestId, IReadOnlyList<int>? Statuses)>();
        var questStatusQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var questConditionQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var allQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var vars = new List<VariableValueConstraint>();

        // Prefer an explicit "trigger" property, but fall back to scanning the container sans actions.
        if (container.TryGetPropertyIgnoreCase("trigger", out var triggerEl) ||
            container.TryGetPropertyIgnoreCase("Trigger", out triggerEl))
        {
            ExtractTriggersRecursive(triggerEl, questStatus, questStatusQuestIds, questConditionQuestIds, allQuestIds, vars);
        }
        else
        {
            foreach (var prop in container.EnumerateObject())
            {
                if (prop.NameEquals("actions") || prop.NameEquals("Actions"))
                    continue;

                ExtractTriggersRecursive(prop.Value, questStatus, questStatusQuestIds, questConditionQuestIds, allQuestIds, vars);
            }
        }

        return new TriggerExtract(questStatus, questStatusQuestIds, questConditionQuestIds, allQuestIds, vars);
    }

    private static void ExtractTriggersRecursive(JsonElement el,
        List<(string QuestId, IReadOnlyList<int>? Statuses)> questStatus,
        HashSet<string> questStatusQuestIds,
        HashSet<string> questConditionQuestIds,
        HashSet<string> allQuestIds,
        List<VariableValueConstraint> variableConstraints)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            if (el.TryGetStringIgnoreCase("type", out var type))
            {
                if (string.Equals(type, "QuestStatus", StringComparison.OrdinalIgnoreCase))
                {
                    if (el.TryGetStringIgnoreCase("QuestId", out var qid) || el.TryGetStringIgnoreCase("questId", out qid))
                    {
                        if (!string.IsNullOrWhiteSpace(qid))
                        {
                            var questId = qid.Trim();
                            var statuses = TryGetIntArrayIgnoreCase(el, "statuses");
                            questStatus.Add((questId, statuses));
                            questStatusQuestIds.Add(questId);
                            allQuestIds.Add(questId);
                        }
                    }
                }
                else if (string.Equals(type, "QuestConditionStatus", StringComparison.OrdinalIgnoreCase))
                {
                    // SPT 4.x uses ConditionId/QuestId/Status(bool) in some dialogue blocks.
                    if (el.TryGetStringIgnoreCase("QuestId", out var qid) || el.TryGetStringIgnoreCase("questId", out qid))
                    {
                        if (!string.IsNullOrWhiteSpace(qid))
                        {
                            var questId = qid.Trim();
                            questConditionQuestIds.Add(questId);
                            allQuestIds.Add(questId);
                        }
                    }
                }
                else if (string.Equals(type, "VariableValue", StringComparison.OrdinalIgnoreCase))
                {
                    if (el.TryGetStringIgnoreCase("variableId", out var vid) || el.TryGetStringIgnoreCase("VariableName", out vid))
                    {
                        if (string.IsNullOrWhiteSpace(vid))
                        {
                            // no-op
                        }
                        else if (TryGetIntIgnoreCase(el, "value", out var v) || TryGetIntIgnoreCase(el, "Value", out v))
                        {
                            var op = el.TryGetStringIgnoreCase("operator", out var oper)
                                ? (oper ?? "==")
                                : "==";

                            variableConstraints.Add(new VariableValueConstraint(vid.Trim(), op.Trim(), v));
                        }
                    }
                }
            }

            foreach (var p in el.EnumerateObject())
            {
                ExtractTriggersRecursive(p.Value, questStatus, questStatusQuestIds, questConditionQuestIds, allQuestIds, variableConstraints);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in el.EnumerateArray())
            {
                ExtractTriggersRecursive(child, questStatus, questStatusQuestIds, questConditionQuestIds, allQuestIds, variableConstraints);
            }
        }
    }

    private static bool TryGetIntIgnoreCase(JsonElement el, string name, out int value)
    {
        value = 0;

        if (!el.TryGetPropertyIgnoreCase(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Number)
        {
            return prop.TryGetInt32(out value);
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var s = prop.GetString();
            return int.TryParse(s, out value);
        }

        return false;
    }

    private static IReadOnlyList<int>? TryGetIntArrayIgnoreCase(JsonElement el, string name)
    {
        if (!el.TryGetPropertyIgnoreCase(name, out var prop) || prop.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var list = new List<int>();
        foreach (var v in prop.EnumerateArray())
        {
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i))
            {
                list.Add(i);
            }
        }

        return list.Count == 0 ? null : list.Distinct().OrderBy(x => x).ToList();
    }

}
