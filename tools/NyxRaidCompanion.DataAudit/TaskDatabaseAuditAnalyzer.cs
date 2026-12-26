using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Indexing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Traders;

namespace NyxRaidCompanion.DataAudit;

/// <summary>
/// Offline analyzer for an SPT server database folder.
/// Harvests live location DB signals (extracts, bosses, loose-loot task items), validates
/// flat map overrides, and emits a compatibility report without SPT runtime dependencies.
/// </summary>
public static partial class TaskDatabaseAuditAnalyzer
{
    private static readonly IReadOnlySet<string> s_nonPlayableLocationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "develop",
        "hideout",
        "privatearea",
        "suburbs",
        "town"
    };

    private static readonly IReadOnlySet<string> s_ignoredGenericBotRoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "assault",
        "cursedAssault",
        "marksman",
        "savage",
        "pmcBEAR",
        "pmcUSEC",
        "gifter",
        "arenaFighterEvent",
        "crazyAssaultEvent",
        "peacemaker"
    };

    private static readonly ISet<string> s_concreteRaidMapIds = new HashSet<string>(
        MapIdentityRegistry.CanonicalIdsInUiOrder,
        StringComparer.OrdinalIgnoreCase);

    private static readonly ISet<string> s_knownRewardTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "GlobalVariable", "LocationUnlock", "TraderDialogueUnlock",
        "Achievement",
        "AssortmentUnlock",
        "Customization",
        "CustomizationDirect",
        "CustomizationOffer",
        "CustomizationUnlock",
        "Experience",
        "Item",
        "NotificationPopup",
        "Pockets",
        "ProductionScheme",
        "Quest",
        "QuestUnlock",
        "Skill",
        "StashRows",
        "Stub",
        "TraderStanding",
        "TraderStandingReset",
        "TraderStandingRestore",
        "TraderUnlock",
        "WebPromoCode",
    };

    public static TaskDatabaseAuditResult Analyze(
        string databasePath,
        TaskMapOverrideFileDto? overridesCatalog = null,
        EventTaskCatalogFileDto? eventCatalog = null,
        string? assetsPath = null,
        bool checkBanners = false)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("Database path is required.", nameof(databasePath));
        }

        var fullDbPath = Path.GetFullPath(databasePath);
        if (!Directory.Exists(fullDbPath))
        {
            throw new DirectoryNotFoundException($"SPT database directory not found: '{fullDbPath}'.");
        }

        var taskItemTpls = LoadTaskItemTpls(fullDbPath);
        var enLocales = LoadEnglishLocales(fullDbPath);
        var configuredEventTaskIds = ReadConfiguredEventTaskIds(fullDbPath);
        var knownEventTaskIds = CollectKnownEventTaskIds(eventCatalog);
        knownEventTaskIds.UnionWith(configuredEventTaskIds);
        var concreteMapsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locationSignals = HarvestLocationSignals(fullDbPath, taskItemTpls, concreteMapsSeen);

        var scopedOverrides = GetResolvableOverrideKeys(overridesCatalog?.ScopedOverrides);
        var tokenOverrides = GetResolvableOverrideKeys(overridesCatalog?.TokenOverrides);

        var tasksPath = Path.Combine(fullDbPath, "templates", "quests.json");
        if (!File.Exists(tasksPath))
        {
            throw new FileNotFoundException($"SPT tasks database not found at '{tasksPath}'.", tasksPath);
        }

        var unknownConditionTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unknownRewardTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var conditionErrors = new List<TaskAuditConditionErrorDto>();
        var eventCandidates = new List<TaskAuditEventCandidateDto>();
        var unresolvedZones = new List<TaskAuditUnresolvedZoneDto>();
        var seenUnresolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dbTaskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var objectiveDiagnostics = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var issues = new List<string>();
        var counts = new Dictionary<string, int>();
        var chapters = InspectStory(fullDbPath, counts, issues);
        var storyIds = new HashSet<string>(chapters, StringComparer.OrdinalIgnoreCase);

        using (var tasksDoc = ParseJsonFile(tasksPath))
        {
            ExpandEventTaskClosure(tasksDoc.RootElement, knownEventTaskIds);

            foreach (var (fallbackKey, taskObj) in EnumerateTasks(tasksDoc.RootElement))
            {
                var taskId = TryGetString(taskObj, "_id")
                    ?? TryGetString(taskObj, "id")
                    ?? fallbackKey;
                if (string.IsNullOrWhiteSpace(taskId))
                {
                    continue;
                }

                taskId = taskId.Trim();
                dbTaskIds.Add(taskId);

                if (TryGetBool(taskObj, "isStoryQuest") == true
                    || TryGetString(taskObj, "traderId") == TraderIdentityRegistry.StorySystem)
                {
                    storyIds.Add(taskId);
                }

                var taskLocales = enLocales;
                if (TryGetObject(taskObj, "localization", out var locales) && TryGetObject(locales, "en", out var english))
                {
                    taskLocales = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var entry in english.EnumerateObject())
                    {
                        if (entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString() is { Length: > 0 } text)
                            taskLocales[entry.Name] = text;
                    }
                }

                var taskName = ResolveTaskTitle(taskId, taskObj, taskLocales);
                var taskConcreteMap = ResolveConcreteMapId(TryGetString(taskObj, "location"));

                InspectRewards(taskObj, unknownRewardTypes);
                InspectEventCandidate(taskId, taskName, taskObj, knownEventTaskIds, eventCandidates);

                if (!TryGetObject(taskObj, "conditions", out var conditionsObj))
                {
                    continue;
                }

                CountUnknownConditions(conditionsObj, unknownConditionTypes);
                if (!TryGetArray(conditionsObj, "AvailableForFinish", out var finishArray))
                {
                    continue;
                }

                if (chapters.Contains(taskId))
                {
                    foreach (var edge in finishArray.EnumerateArray())
                        if (TryGetString(edge, "target") is { } target) storyIds.Add(target);
                }

                var roots = finishArray.EnumerateArray().ToList();
                IReadOnlyList<TaskIndexObjectiveDto> objectives;
                try
                {
                    // Objective flattening may count a root again or combine its children into one leaf.
                    objectiveDiagnostics.Clear();
                    objectives = ConditionFlattener.BuildObjectives(roots, objectiveDiagnostics);
                }
                catch (TaskDataBoundsException ex)
                {
                    conditionErrors.Add(new TaskAuditConditionErrorDto(
                        TaskId: taskId,
                        TaskName: taskName,
                        ConditionType: ex.ConditionType,
                        Path: ex.Path,
                        Message: ex.Message));
                    continue;
                }

                foreach (var objective in objectives)
                {
                    foreach (var leaf in objective.Leaves)
                    {
                        InspectLeafZoneResolution(
                            taskId,
                            taskName,
                            taskConcreteMap,
                            leaf,
                            taskItemTpls,
                            taskLocales,
                            enLocales,
                            locationSignals,
                            scopedOverrides,
                            tokenOverrides,
                            unresolvedZones,
                            seenUnresolvedKeys);
                    }
                }
            }
        }

        storyIds.IntersectWith(dbTaskIds);
        InspectCatalogs(assetsPath, dbTaskIds, chapters, counts, issues);
        InspectMaps(fullDbPath, checkBanners, locationSignals, counts, issues);

        var sortedUnknownConditions = unknownConditionTypes
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var sortedUnknownRewards = unknownRewardTypes
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var orderedUnresolved = unresolvedZones
            .Select(z => z with { IsStoryline = storyIds.Contains(z.TaskId) })
            .OrderBy(z => z.ZoneType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(z => z.ZoneId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(z => z.TaskId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        TaskAuditResolutionDto Resolution(bool story, int total)
        {
            var rows = orderedUnresolved.Where(z => z.IsStoryline == story).ToList();
            var items = rows.Count(z => z.IsTaskItem);
            var extracts = rows.Count(z => z.ZoneType == "extract");
            return new(total, rows.Count - items - extracts, items, extracts);
        }

        var report = new TaskDatabaseAuditReportDto(
            DatabasePath: fullDbPath,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            TaskCount: dbTaskIds.Count,
            ConcreteMapCount: concreteMapsSeen.Count,
            ExtractSignalCount: locationSignals.ExtractToMaps.Count,
            BossSignalCount: locationSignals.BossRoleToMaps.Count,
            TaskItemSignalCount: locationSignals.TaskItemTplToMaps.Count,
            OverrideEntryCount: scopedOverrides.Count + tokenOverrides.Count,
            UnresolvedZoneCount: orderedUnresolved.Count,
            UnknownConditionTypes: sortedUnknownConditions,
            ConditionDataErrors: conditionErrors
                .OrderBy(e => e.TaskId, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UnknownRewardTypes: sortedUnknownRewards,
            UnresolvedZones: orderedUnresolved,
            UnclassifiedEventCandidates: eventCandidates
                .OrderBy(e => e.TaskId, StringComparer.OrdinalIgnoreCase)
                .ToList())
        {
            SideTasks = Resolution(false, dbTaskIds.Count - storyIds.Count),
            Storyline = Resolution(true, storyIds.Count),
            IntegrityCounts = counts,
            IntegrityIssues = issues,
            Warnings = configuredEventTaskIds
                .Where(id => !dbTaskIds.Contains(id))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .Select(id => $"Seasonal event task '{id}' is missing from the task database.")
                .ToArray(),
        };

        return new TaskDatabaseAuditResult(report, locationSignals);
    }

    public static string FormatMarkdownReport(TaskDatabaseAuditReportDto report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine("# Task Database Audit Report");
        sb.AppendLine();
        sb.Append("- Database: `").Append(report.DatabasePath).AppendLine("`");
        sb.Append("- Generated: `").Append(report.GeneratedAtUtc).AppendLine("`");
        sb.Append("- Tasks scanned: **").Append(report.TaskCount).AppendLine("**");
        sb.Append("- Concrete maps scanned: **").Append(report.ConcreteMapCount).AppendLine("**");
        sb.Append("- DB extract signals: **").Append(report.ExtractSignalCount).AppendLine("**");
        sb.Append("- DB boss/escort role signals: **").Append(report.BossSignalCount).AppendLine("**");
        sb.Append("- DB loose-loot task item signals: **").Append(report.TaskItemSignalCount).AppendLine("**");
        sb.Append("- Flat map overrides loaded: **").Append(report.OverrideEntryCount).AppendLine("**");
        sb.Append("- Unresolved zone/item/extract occurrences: **").Append(report.UnresolvedZoneCount).AppendLine("**");
        sb.AppendLine();

        sb.AppendLine("| Task group | Scanned | Unresolved zones | Items | Extracts |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        void Row(string group, TaskAuditResolutionDto r) =>
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {group} | {r.Tasks} | {r.Zones} | {r.Items} | {r.Extracts} |");
        Row("Side tasks", report.SideTasks);
        Row("Storyline", report.Storyline);
        sb.AppendLine();
        AppendCountDictionary(sb, "Integrity checks", report.IntegrityCounts);
        sb.AppendLine("## Integrity issues").AppendLine();
        if (report.IntegrityIssues.Count == 0) sb.AppendLine("None.");
        foreach (var issue in report.IntegrityIssues) sb.Append("- ").AppendLine(issue);
        sb.AppendLine();

        AppendCountDictionary(sb, "Unknown Condition Types", report.UnknownConditionTypes);
        AppendCountDictionary(sb, "Unknown Reward Types", report.UnknownRewardTypes);

        if (report.Warnings.Count > 0)
        {
            sb.AppendLine("## Warnings");
            sb.AppendLine();
            foreach (var warning in report.Warnings)
            {
                sb.Append("- ").AppendLine(warning);
            }

            sb.AppendLine();
        }

        sb.AppendLine("## Condition Data Errors");
        sb.AppendLine();
        if (report.ConditionDataErrors.Count == 0)
        {
            sb.AppendLine("None.");
        }
        else
        {
            foreach (var err in report.ConditionDataErrors)
            {
                sb.Append("- `").Append(err.TaskId).Append("` (").Append(err.TaskName).Append(") [")
                    .Append(err.ConditionType ?? "unknown").Append(" @ ").Append(err.Path ?? "?").Append("]: ")
                    .AppendLine(err.Message);
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Unresolved Zone / Item / Extract Occurrences");
        sb.AppendLine();
        if (report.UnresolvedZones.Count == 0)
        {
            sb.AppendLine("None.");
        }
        else
        {
            foreach (var z in report.UnresolvedZones)
            {
                sb.Append(z.IsStoryline ? "- Storyline `" : "- Side task `").Append(z.ZoneId).Append("` (`").Append(z.ZoneType).Append("`")
                    .Append(z.IsTaskItem ? ", taskItem" : string.Empty)
                    .Append(") — Task `").Append(z.TaskId).Append("` (").Append(z.TaskName)
                    .Append("), Condition `").Append(z.ConditionId).AppendLine("`");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Unclassified Event Candidates");
        sb.AppendLine();
        if (report.UnclassifiedEventCandidates.Count == 0)
        {
            sb.AppendLine("None.");
        }
        else
        {
            foreach (var ev in report.UnclassifiedEventCandidates)
            {
                sb.Append("- `").Append(ev.TaskId).Append("` (").Append(ev.TaskName).Append("): ").AppendLine(ev.Reason);
            }
        }

        return sb.ToString();
    }

    private static void InspectLeafZoneResolution(
        string taskId,
        string taskName,
        string? taskConcreteMap,
        TaskIndexObjectiveLeafDto leaf,
        HashSet<string> taskItemTpls,
        Dictionary<string, string> taskLocales,
        Dictionary<string, string> enLocales,
        TaskAuditLocationSignalsDto signals,
        HashSet<string> scopedOverrides,
        HashSet<string> tokenOverrides,
        List<TaskAuditUnresolvedZoneDto> unresolvedZones,
        HashSet<string> seenUnresolvedKeys)
    {
        var leafMap = ResolveLeafExplicitMap(leaf.LocationId) ?? taskConcreteMap;
        var hasScopedOverride = scopedOverrides.Contains($"{taskId}:{leaf.ConditionId}");
        var objectiveText = TryResolveConditionText(leaf, taskLocales) ?? TryResolveConditionText(leaf, enLocales);
        var hasLocaleHint = MapLocaleTextMatcher.TryMatchSingleCanonicalMap(objectiveText, out _)
            || HasExplicitMapAlternatives(objectiveText);

        void ConsiderToken(string token, string zoneType, bool isTaskItem, bool checkExtractSignals, bool checkTaskItemSignals)
        {
            var trimmed = token.Trim();
            if (trimmed.Length == 0)
            {
                return;
            }

            if (leafMap is not null || hasScopedOverride || hasLocaleHint)
            {
                return;
            }

            if (tokenOverrides.Contains(trimmed))
            {
                return;
            }

            if (checkExtractSignals && signals.ExtractToMaps.ContainsKey(trimmed))
            {
                return;
            }

            if (checkTaskItemSignals && signals.TaskItemTplToMaps.ContainsKey(trimmed))
            {
                return;
            }

            var dedupKey = $"{trimmed}|{taskId}|{leaf.ConditionId}";
            if (seenUnresolvedKeys.Add(dedupKey))
            {
                unresolvedZones.Add(new TaskAuditUnresolvedZoneDto(
                    ZoneId: trimmed,
                    ZoneType: zoneType,
                    IsTaskItem: isTaskItem,
                    TaskId: taskId,
                    TaskName: taskName,
                    ConditionId: leaf.ConditionId));
            }
        }

        var derivedZoneType = DeriveZoneTypeFromConditionType(leaf.ConditionType);

        if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
        {
            var zoneType = string.Equals(derivedZoneType, "unknown", StringComparison.OrdinalIgnoreCase)
                ? "zone"
                : derivedZoneType;
            ConsiderToken(leaf.ZoneId, zoneType, isTaskItem: false, checkExtractSignals: false, checkTaskItemSignals: false);
        }

        if (!string.IsNullOrWhiteSpace(leaf.ExitName))
        {
            ConsiderToken(leaf.ExitName, "extract", isTaskItem: false, checkExtractSignals: true, checkTaskItemSignals: false);
        }

        if (string.Equals(leaf.ConditionType, "VisitPlace", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(leaf.Target))
        {
            ConsiderToken(leaf.Target, "visit", isTaskItem: false, checkExtractSignals: false, checkTaskItemSignals: false);
        }

        if ((string.Equals(leaf.ConditionType, "FindItem", StringComparison.OrdinalIgnoreCase)
                || string.Equals(leaf.ConditionType, "CollectItem", StringComparison.OrdinalIgnoreCase))
            && leaf.RequiredItems is not null)
        {
            foreach (var req in leaf.RequiredItems)
            {
                if (req.TargetItemTpls is null || req.TargetItemTpls.Count != 1)
                {
                    continue;
                }

                var tpl = req.TargetItemTpls[0]?.Trim();
                if (!string.IsNullOrWhiteSpace(tpl) && taskItemTpls.Contains(tpl))
                {
                    ConsiderToken(tpl, "item", isTaskItem: true, checkExtractSignals: false, checkTaskItemSignals: true);
                }
            }
        }
    }

    // Only accept an explicit list of alternatives. A route between two maps is ambiguous.
    private static bool HasExplicitMapAlternatives(string? text)
    {
        if (text == null || text.Contains("any location", StringComparison.OrdinalIgnoreCase)
            || text.Contains("excluding", StringComparison.OrdinalIgnoreCase)
            || text.Contains("except", StringComparison.OrdinalIgnoreCase)) return false;

        var start = text.LastIndexOf(" on ", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return false;
        var list = text[(start + 4)..].TrimEnd('.');
        if (!list.Contains(" or ", StringComparison.Ordinal)) return false;
        var parts = list.Replace(" or ", ",", StringComparison.Ordinal)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length > 1 && parts.All(part => MapLocaleTextMatcher.TryMatchSingleCanonicalMap(part, out _));
    }

    private static string? TryResolveConditionText(TaskIndexObjectiveLeafDto leaf, Dictionary<string, string> enLocales)
    {
        if (!string.IsNullOrWhiteSpace(leaf.ObjectiveLocaleKey)
            && enLocales.TryGetValue(leaf.ObjectiveLocaleKey, out var byKey)
            && !string.IsNullOrWhiteSpace(byKey))
        {
            return byKey;
        }

        if (!string.IsNullOrWhiteSpace(leaf.ConditionId)
            && enLocales.TryGetValue(leaf.ConditionId, out var byCondId)
            && !string.IsNullOrWhiteSpace(byCondId))
        {
            return byCondId;
        }

        return leaf.ObjectiveText;
    }

    private static string? ResolveLeafExplicitMap(string? rawLocationId)
    {
        if (string.IsNullOrWhiteSpace(rawLocationId))
        {
            return null;
        }

        var trimmed = rawLocationId.Trim();
        if (trimmed.Equals("any", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!trimmed.Contains(','))
        {
            return ResolveConcreteMapId(trimmed);
        }

        foreach (var raw in trimmed.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (s_nonPlayableLocationIds.Contains(raw))
            {
                continue;
            }

            var resolved = ResolveConcreteMapId(raw);
            if (resolved is not null)
            {
                return resolved;
            }
        }

        return null;
    }

    private static TaskAuditLocationSignalsDto HarvestLocationSignals(
        string dbPath,
        HashSet<string> taskItemTpls,
        HashSet<string> concreteMapsSeen)
    {
        var extractSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var bossSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var itemSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var locationsRoot = Path.Combine(dbPath, "locations");
        if (!Directory.Exists(locationsRoot))
        {
            return new TaskAuditLocationSignalsDto(Freeze(extractSets), Freeze(bossSets), Freeze(itemSets));
        }

        foreach (var dir in Directory.GetDirectories(locationsRoot))
        {
            var dirName = Path.GetFileName(dir);
            if (s_nonPlayableLocationIds.Contains(dirName))
            {
                continue;
            }

            var baseJsonPath = Path.Combine(dir, "base.json");
            if (!File.Exists(baseJsonPath))
            {
                continue;
            }

            using var baseDoc = ParseJsonFile(baseJsonPath);
            var root = baseDoc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rawId = TryGetString(root, "_Id") ?? TryGetString(root, "Id") ?? dirName;
            if (s_nonPlayableLocationIds.Contains(rawId))
            {
                continue;
            }

            var mapId = ResolveConcreteMapId(rawId) ?? ResolveConcreteMapId(dirName);
            if (mapId is null || s_nonPlayableLocationIds.Contains(mapId))
            {
                continue;
            }

            concreteMapsSeen.Add(mapId);

            HarvestExtractsFromArrayProperty(root, "exits", mapId, extractSets);
            HarvestExtractsFromArrayProperty(root, "secretExits", mapId, extractSets);
            HarvestExtractsFromArrayProperty(root, "transits", mapId, extractSets);
            HarvestAllExtractsFile(Path.Combine(dir, "allExtracts.json"), mapId, extractSets);
            HarvestBossSpawns(root, mapId, bossSets);
            HarvestLooseLootTaskItems(Path.Combine(dir, "looseLoot.json"), mapId, taskItemTpls, itemSets);
        }

        return new TaskAuditLocationSignalsDto(
            Freeze(extractSets),
            Freeze(bossSets),
            Freeze(itemSets));
    }

    private static void HarvestExtractsFromArrayProperty(
        JsonElement root,
        string propertyName,
        string mapId,
        Dictionary<string, HashSet<string>> extractSets)
    {
        if (!TryGetArray(root, propertyName, out var exitsArray))
        {
            return;
        }

        foreach (var exitObj in exitsArray.EnumerateArray())
        {
            var exitName = TryGetString(exitObj, "Name") ?? TryGetString(exitObj, "name");
            if (!string.IsNullOrWhiteSpace(exitName))
            {
                AddSignal(extractSets, exitName.Trim(), mapId);
            }
        }
    }

    private static void HarvestAllExtractsFile(
        string allExtractsPath,
        string mapId,
        Dictionary<string, HashSet<string>> extractSets)
    {
        if (!File.Exists(allExtractsPath))
        {
            return;
        }

        using var doc = ParseJsonFile(allExtractsPath);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var extractObj in doc.RootElement.EnumerateArray())
        {
            var name = TryGetString(extractObj, "Name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                AddSignal(extractSets, name.Trim(), mapId);
            }
        }
    }

    private static void HarvestBossSpawns(
        JsonElement root,
        string mapId,
        Dictionary<string, HashSet<string>> bossSets)
    {
        if (!TryGetArray(root, "BossLocationSpawn", out var bossArray))
        {
            return;
        }

        foreach (var bossObj in bossArray.EnumerateArray())
        {
            if (TryGetDouble(bossObj, "BossChance") is <= 0)
            {
                continue;
            }

            var bossName = TryGetString(bossObj, "BossName")?.Trim();
            if (!string.IsNullOrWhiteSpace(bossName) && !s_ignoredGenericBotRoles.Contains(bossName))
            {
                AddSignal(bossSets, bossName, mapId);
            }

            var escortType = TryGetString(bossObj, "BossEscortType")?.Trim();
            var escortAmount = TryGetString(bossObj, "BossEscortAmount");
            if (ShouldIncludeEscort(bossName, escortType, escortAmount, hasAmountProperty: escortAmount is not null))
            {
                AddSignal(bossSets, escortType!, mapId);
            }

            if (TryGetArray(bossObj, "Supports", out var supportsArray))
            {
                foreach (var supportObj in supportsArray.EnumerateArray())
                {
                    var supportRole = TryGetString(supportObj, "BossEscortType")?.Trim();
                    var supportAmount = TryGetString(supportObj, "BossEscortAmount");
                    if (ShouldIncludeEscort(bossName, supportRole, supportAmount, hasAmountProperty: supportAmount is not null))
                    {
                        AddSignal(bossSets, supportRole!, mapId);
                    }
                }
            }
        }
    }

    private static bool ShouldIncludeEscort(string? bossName, string? role, string? amountText, bool hasAmountProperty)
    {
        if (string.IsNullOrWhiteSpace(role) || s_ignoredGenericBotRoles.Contains(role))
        {
            return false;
        }

        if (string.Equals(bossName, "bossKnight", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(role, "exUsec", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!hasAmountProperty)
        {
            return true;
        }

        foreach (var part in amountText!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0)
            {
                return true;
            }
        }

        return false;
    }

    private static void HarvestLooseLootTaskItems(
        string looseLootPath,
        string mapId,
        HashSet<string> taskItemTpls,
        Dictionary<string, HashSet<string>> itemSets)
    {
        if (!File.Exists(looseLootPath))
        {
            return;
        }

        using var doc = ParseJsonFile(looseLootPath);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        ScanSpawnpointsProperty(root, "spawnpoints", mapId, taskItemTpls, itemSets);
        ScanSpawnpointsProperty(root, "spawnpointsForced", mapId, taskItemTpls, itemSets);
    }

    private static void ScanSpawnpointsProperty(
        JsonElement root,
        string propertyName,
        string mapId,
        HashSet<string> taskItemTpls,
        Dictionary<string, HashSet<string>> itemSets)
    {
        if (!TryGetArray(root, propertyName, out var spawnpoints))
        {
            return;
        }

        foreach (var sp in spawnpoints.EnumerateArray())
        {
            if (!TryGetObject(sp, "template", out var templateObj) ||
                !TryGetArray(templateObj, "Items", out var items))
            {
                continue;
            }

            foreach (var item in items.EnumerateArray())
            {
                var tpl = TryGetString(item, "_tpl")?.Trim();
                if (!string.IsNullOrWhiteSpace(tpl) && taskItemTpls.Contains(tpl))
                {
                    AddSignal(itemSets, tpl, mapId);
                }
            }
        }
    }

    private static void AddSignal(Dictionary<string, HashSet<string>> sets, string key, string mapId)
    {
        if (!sets.TryGetValue(key, out var maps))
        {
            maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            sets[key] = maps;
        }

        maps.Add(mapId);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> Freeze(Dictionary<string, HashSet<string>> sets)
    {
        return sets.ToDictionary(
            static kv => kv.Key,
            static kv => (IReadOnlyList<string>)kv.Value
                .OrderBy(MapIdentityRegistry.GetUiOrderIndex)
                .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void AppendCountDictionary(
        StringBuilder sb,
        string heading,
        IReadOnlyDictionary<string, int> counts)
    {
        sb.Append("## ").AppendLine(heading);
        sb.AppendLine();
        if (counts.Count == 0)
        {
            sb.AppendLine("None.");
        }
        else
        {
            foreach (var kv in counts)
            {
                sb.Append("- `").Append(kv.Key).Append("`: ").AppendLine(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
        }

        sb.AppendLine();
    }

    private static HashSet<string> LoadTaskItemTpls(string dbPath)
    {
        var taskItemTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var itemsPath = Path.Combine(dbPath, "templates", "items.json");
        if (!File.Exists(itemsPath))
        {
            return taskItemTpls;
        }

        using var doc = ParseJsonFile(itemsPath);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return taskItemTpls;
        }

        foreach (var itemProp in doc.RootElement.EnumerateObject())
        {
            if (itemProp.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (TryGetObject(itemProp.Value, "_props", out var propsObj)
                && TryGetBool(propsObj, "QuestItem") == true)
            {
                taskItemTpls.Add(itemProp.Name.Trim());
            }
        }

        return taskItemTpls;
    }

    private static Dictionary<string, string> LoadEnglishLocales(string dbPath)
    {
        var locales = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var enPath = Path.Combine(dbPath, "locales", "global", "en.json");
        if (!File.Exists(enPath))
        {
            return locales;
        }

        using var doc = ParseJsonFile(enPath);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return locales;
        }

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var val = prop.Value.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    locales[prop.Name] = val.Trim();
                }
            }
        }

        return locales;
    }

    private static HashSet<string> CollectKnownEventTaskIds(EventTaskCatalogFileDto? catalog)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog is not null)
        {
            foreach (var gate in catalog.AdditionalGates)
            {
                if (!string.IsNullOrWhiteSpace(gate.TaskId))
                {
                    ids.Add(gate.TaskId.Trim());
                }
            }

            foreach (var key in catalog.ChainCategoryOverrides.Keys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    ids.Add(key.Trim());
                }
            }

            foreach (var legacyList in new[]
                     {
                         catalog.HalloweenTaskIds,
                         catalog.ChristmasTaskIds,
                         catalog.GeneralTaskIds,
                         catalog.MortarStrikesTaskIds
                     })
            {
                if (legacyList is null)
                {
                    continue;
                }

                foreach (var id in legacyList)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        ids.Add(id.Trim());
                    }
                }
            }
        }

        return ids;
    }

    private static HashSet<string> ReadConfiguredEventTaskIds(string fullDbPath)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var taskConfigPath = Path.GetFullPath(Path.Combine(fullDbPath, "..", "configs", "quest.json"));
        if (File.Exists(taskConfigPath))
        {
            using var taskConfigDoc = ParseJsonFile(taskConfigPath);
            if (TryGetObject(taskConfigDoc.RootElement, "eventQuests", out var eventTasksObj))
            {
                foreach (var prop in eventTasksObj.EnumerateObject())
                {
                    if (!string.IsNullOrWhiteSpace(prop.Name))
                    {
                        ids.Add(prop.Name.Trim());
                    }
                }
            }
        }

        return ids;
    }

    private static void ExpandEventTaskClosure(JsonElement tasksRoot, HashSet<string> knownEventTaskIds)
    {
        if (knownEventTaskIds.Count == 0)
        {
            return;
        }

        var dependentsByPrerequisiteId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (fallbackKey, taskObj) in EnumerateTasks(tasksRoot))
        {
            var taskId = (TryGetString(taskObj, "_id")
                ?? TryGetString(taskObj, "id")
                ?? fallbackKey)?.Trim();
            if (string.IsNullOrWhiteSpace(taskId))
            {
                continue;
            }

            if (!TryGetObject(taskObj, "conditions", out var conditionsObj)
                || !TryGetArray(conditionsObj, "AvailableForStart", out var startArray))
            {
                continue;
            }

            CollectStartTaskPrerequisites(startArray, taskId, dependentsByPrerequisiteId);
        }

        var pending = new Stack<string>(knownEventTaskIds);
        while (pending.Count > 0)
        {
            var currentTaskId = pending.Pop();
            if (!dependentsByPrerequisiteId.TryGetValue(currentTaskId, out var dependents))
            {
                continue;
            }

            foreach (var dependentTaskId in dependents)
            {
                if (knownEventTaskIds.Add(dependentTaskId))
                {
                    pending.Push(dependentTaskId);
                }
            }
        }
    }

    private static void CollectStartTaskPrerequisites(
        JsonElement element,
        string dependentTaskId,
        Dictionary<string, HashSet<string>> dependentsByPrerequisiteId)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var conditionType = TryGetString(element, "conditionType");
            if (string.Equals(conditionType?.Trim(), "Quest", StringComparison.OrdinalIgnoreCase)
                && !TaskExclusion.IsExclusion(ConditionFlattener.ReadTaskStatuses(element))
                && element.TryGetProperty("target", out var targetProp))
            {
                if (targetProp.ValueKind == JsonValueKind.String)
                {
                    AddPrerequisiteEdge(targetProp.GetString(), dependentTaskId, dependentsByPrerequisiteId);
                }
                else if (targetProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var targetItem in targetProp.EnumerateArray())
                    {
                        if (targetItem.ValueKind == JsonValueKind.String)
                        {
                            AddPrerequisiteEdge(targetItem.GetString(), dependentTaskId, dependentsByPrerequisiteId);
                        }
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                CollectStartTaskPrerequisites(prop.Value, dependentTaskId, dependentsByPrerequisiteId);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectStartTaskPrerequisites(item, dependentTaskId, dependentsByPrerequisiteId);
            }
        }
    }

    private static void AddPrerequisiteEdge(
        string? prerequisiteTaskId,
        string dependentTaskId,
        Dictionary<string, HashSet<string>> dependentsByPrerequisiteId)
    {
        var trimmed = prerequisiteTaskId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        if (!dependentsByPrerequisiteId.TryGetValue(trimmed, out var dependents))
        {
            dependents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dependentsByPrerequisiteId[trimmed] = dependents;
        }

        dependents.Add(dependentTaskId);
    }

    private static HashSet<string> GetResolvableOverrideKeys(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? overrides)
    {
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (overrides is null)
        {
            return keys;
        }

        foreach (var (key, maps) in overrides)
        {
            if (!string.IsNullOrWhiteSpace(key)
                && maps is not null
                && maps.Any(map => MapIdentityRegistry.TryResolveCanonicalId(map) is not null))
            {
                keys.Add(key.Trim());
            }
        }

        return keys;
    }

    private static void CountUnknownConditions(JsonElement element, Dictionary<string, int> counts)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                CountUnknownConditions(child, counts);
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            var type = (TryGetString(element, "conditionType") ?? TryGetString(element, "ConditionType"))?.Trim();
            if (!string.IsNullOrEmpty(type) && !TaskConditionTypes.IsKnown(type))
            {
                counts.TryGetValue(type, out var count);
                counts[type] = count + 1;
            }

            foreach (var child in element.EnumerateObject())
            {
                CountUnknownConditions(child.Value, counts);
            }
        }
    }

    private static void InspectRewards(JsonElement taskObj, Dictionary<string, int> unknownRewardTypes)
    {
        if (!TryGetObject(taskObj, "rewards", out var rewardsObj))
        {
            return;
        }

        foreach (var stageProp in rewardsObj.EnumerateObject())
        {
            if (stageProp.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var reward in stageProp.Value.EnumerateArray())
            {
                var rewardType = TryGetString(reward, "type");
                if (string.IsNullOrWhiteSpace(rewardType))
                {
                    continue;
                }

                var trimmed = rewardType.Trim();
                if (!s_knownRewardTypes.Contains(trimmed))
                {
                    unknownRewardTypes.TryGetValue(trimmed, out var count);
                    unknownRewardTypes[trimmed] = count + 1;
                }
            }
        }
    }

    private static void InspectEventCandidate(
        string taskId,
        string taskName,
        JsonElement taskObj,
        HashSet<string> knownEventTaskIds,
        List<TaskAuditEventCandidateDto> candidates)
    {
        if (knownEventTaskIds.Contains(taskId))
        {
            return;
        }

        var taskType = TryGetString(taskObj, "type");
        var internalName = TryGetString(taskObj, "QuestName") ?? string.Empty;

        if (string.Equals(taskType, "Event", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new TaskAuditEventCandidateDto(taskId, taskName, "Task type is 'Event'"));
            return;
        }

        var combined = $"{internalName} {taskName}";
        if (combined.Contains("halloween", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("christmas", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("mortar", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("event", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new TaskAuditEventCandidateDto(taskId, taskName, "Name contains event-related keyword"));
        }
    }

    private static string? ResolveConcreteMapId(string? rawLocation)
    {
        if (string.IsNullOrWhiteSpace(rawLocation))
        {
            return null;
        }

        var resolvedMapId = MapIdentityRegistry.TryResolveCanonicalId(rawLocation.Trim());
        if (resolvedMapId is null)
        {
            return null;
        }

        return s_concreteRaidMapIds.Contains(resolvedMapId) ? resolvedMapId : null;
    }

    private static string DeriveZoneTypeFromConditionType(string? conditionType)
    {
        if (string.IsNullOrWhiteSpace(conditionType))
        {
            return "unknown";
        }

        return conditionType.Trim() switch
        {
            "PlaceBeacon" or "LeaveItemAtLocation" or "PlaceItem" or "LeaveItemAtLocationCondition" => "item",
            "VisitPlace" => "visit",
            "InZone" or "ConditionZone" or "ConditionInZone" => "zone",
            "LaunchFlare" => "flare",
            "ExitName" or "ExitStatus" => "extract",
            _ => "unknown"
        };
    }

    private static string ResolveTaskTitle(string taskId, JsonElement taskObj, Dictionary<string, string> enLocales)
    {
        if (enLocales.TryGetValue($"{taskId} name", out var localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        var nameKey = TryGetString(taskObj, "name");
        if (!string.IsNullOrWhiteSpace(nameKey) && enLocales.TryGetValue(nameKey.Trim(), out var byKey))
        {
            return byKey;
        }

        return TryGetString(taskObj, "QuestName") ?? nameKey ?? taskId;
    }

    private static IEnumerable<(string? Key, JsonElement Task)> EnumerateTasks(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    yield return (prop.Name, prop.Value);
                }
            }
        }
        else if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in root.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Object)
                {
                    yield return (null, el);
                }
            }
        }
    }

    private static JsonDocument ParseJsonFile(string path)
    {
        var json = File.ReadAllText(path, Encoding.UTF8);
        return JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
    }

    private static bool TryGetObject(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static bool TryGetArray(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string name)
    {
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static bool? TryGetBool(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static double? TryGetDouble(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var number))
        {
            return number;
        }

        return null;
    }
}
