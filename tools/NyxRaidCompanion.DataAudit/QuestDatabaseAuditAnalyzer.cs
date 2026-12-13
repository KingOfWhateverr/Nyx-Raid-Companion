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

namespace NyxRaidCompanion.DataAudit;

/// <summary>
/// Offline analyzer for an SPT server database folder.
/// Harvests live location DB signals (extracts, bosses, loose-loot quest items), validates
/// flat map overrides, and emits a compatibility report without SPT runtime dependencies.
/// </summary>
public static class QuestDatabaseAuditAnalyzer
{
    private static readonly IReadOnlySet<string> s_nonPlayableLocationIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "develop",
        "hideout",
        "privatearea",
        "suburbs",
        "terminal",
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
        "Achievement",
        "AssortmentUnlock",
        "Customization",
        "CustomizationDirect",
        "CustomizationUnlock",
        "Experience",
        "Item",
        "NotificationPopup",
        "Pockets",
        "ProductionScheme",
        "QuestUnlock",
        "Skill",
        "TraderStanding",
        "TraderStandingRestore",
        "TraderUnlock",
        "WebPromoCode",
    };

    public static QuestDatabaseAuditResult Analyze(
        string databasePath,
        QuestMapOverrideFileDto? overridesCatalog = null,
        EventQuestCatalogFileDto? eventCatalog = null)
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

        var questItemTpls = LoadQuestItemTpls(fullDbPath);
        var enLocales = LoadEnglishLocales(fullDbPath);
        var knownEventQuestIds = CollectKnownEventQuestIds(fullDbPath, eventCatalog);
        var concreteMapsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locationSignals = HarvestLocationSignals(fullDbPath, questItemTpls, concreteMapsSeen);

        var scopedOverrides = new HashSet<string>(
            overridesCatalog?.ScopedOverrides?.Keys ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        var tokenOverrides = new HashSet<string>(
            overridesCatalog?.TokenOverrides?.Keys ?? Enumerable.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        var questsPath = Path.Combine(fullDbPath, "templates", "quests.json");
        if (!File.Exists(questsPath))
        {
            throw new FileNotFoundException($"SPT quests database not found at '{questsPath}'.", questsPath);
        }

        var unknownConditionTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unknownRewardTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var conditionErrors = new List<QuestAuditConditionErrorDto>();
        var eventCandidates = new List<QuestAuditEventCandidateDto>();
        var unresolvedZones = new List<QuestAuditUnresolvedZoneDto>();
        var seenUnresolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dbQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var questsDoc = ParseJsonFile(questsPath))
        {
            ExpandEventQuestClosure(questsDoc.RootElement, knownEventQuestIds);

            foreach (var (fallbackKey, questObj) in EnumerateQuests(questsDoc.RootElement))
            {
                var questId = TryGetString(questObj, "_id")
                    ?? TryGetString(questObj, "id")
                    ?? fallbackKey;
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                questId = questId.Trim();
                dbQuestIds.Add(questId);

                var questName = ResolveQuestTitle(questId, questObj, enLocales);
                var questConcreteMap = ResolveConcreteMapId(TryGetString(questObj, "location"));

                InspectRewards(questObj, unknownRewardTypes);
                InspectEventCandidate(questId, questName, questObj, knownEventQuestIds, eventCandidates);

                if (!TryGetObject(questObj, "conditions", out var conditionsObj)
                    || !TryGetArray(conditionsObj, "AvailableForFinish", out var finishArray))
                {
                    continue;
                }

                var roots = finishArray.EnumerateArray().ToList();
                IReadOnlyList<QuestIndexObjectiveDto> objectives;
                try
                {
                    objectives = ConditionFlattener.BuildObjectives(roots, unknownConditionTypes);
                }
                catch (QuestDataBoundsException ex)
                {
                    conditionErrors.Add(new QuestAuditConditionErrorDto(
                        QuestId: questId,
                        QuestName: questName,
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
                            questId,
                            questName,
                            questConcreteMap,
                            leaf,
                            questItemTpls,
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

        var sortedUnknownConditions = unknownConditionTypes
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var sortedUnknownRewards = unknownRewardTypes
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var orderedUnresolved = unresolvedZones
            .OrderBy(z => z.ZoneType, StringComparer.OrdinalIgnoreCase)
            .ThenBy(z => z.ZoneId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(z => z.QuestId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var report = new QuestDatabaseAuditReportDto(
            DatabasePath: fullDbPath,
            GeneratedAtUtc: DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            QuestCount: dbQuestIds.Count,
            ConcreteMapCount: concreteMapsSeen.Count,
            ExtractSignalCount: locationSignals.ExtractToMaps.Count,
            BossSignalCount: locationSignals.BossRoleToMaps.Count,
            QuestItemSignalCount: locationSignals.QuestItemTplToMaps.Count,
            OverrideEntryCount: scopedOverrides.Count + tokenOverrides.Count,
            UnresolvedZoneCount: orderedUnresolved.Count,
            UnknownConditionTypes: sortedUnknownConditions,
            ConditionDataErrors: conditionErrors
                .OrderBy(e => e.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UnknownRewardTypes: sortedUnknownRewards,
            UnresolvedZones: orderedUnresolved,
            UnclassifiedEventCandidates: eventCandidates
                .OrderBy(e => e.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList());

        return new QuestDatabaseAuditResult(report, locationSignals);
    }

    public static string FormatMarkdownReport(QuestDatabaseAuditReportDto report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine("# Quest Database Audit Report");
        sb.AppendLine();
        sb.Append("- Database: `").Append(report.DatabasePath).AppendLine("`");
        sb.Append("- Generated: `").Append(report.GeneratedAtUtc).AppendLine("`");
        sb.Append("- Quests scanned: **").Append(report.QuestCount).AppendLine("**");
        sb.Append("- Concrete maps scanned: **").Append(report.ConcreteMapCount).AppendLine("**");
        sb.Append("- DB extract signals: **").Append(report.ExtractSignalCount).AppendLine("**");
        sb.Append("- DB boss/escort role signals: **").Append(report.BossSignalCount).AppendLine("**");
        sb.Append("- DB loose-loot quest item signals: **").Append(report.QuestItemSignalCount).AppendLine("**");
        sb.Append("- Flat map overrides loaded: **").Append(report.OverrideEntryCount).AppendLine("**");
        sb.Append("- Unresolved zone/item/extract occurrences: **").Append(report.UnresolvedZoneCount).AppendLine("**");
        sb.AppendLine();

        AppendCountDictionary(sb, "Unknown Condition Types", report.UnknownConditionTypes);
        AppendCountDictionary(sb, "Unknown Reward Types", report.UnknownRewardTypes);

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
                sb.Append("- `").Append(err.QuestId).Append("` (").Append(err.QuestName).Append(") [")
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
                sb.Append("- `").Append(z.ZoneId).Append("` (`").Append(z.ZoneType).Append("`")
                    .Append(z.IsQuestItem ? ", questItem" : string.Empty)
                    .Append(") — Quest `").Append(z.QuestId).Append("` (").Append(z.QuestName)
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
                sb.Append("- `").Append(ev.QuestId).Append("` (").Append(ev.QuestName).Append("): ").AppendLine(ev.Reason);
            }
        }

        return sb.ToString();
    }

    private static void InspectLeafZoneResolution(
        string questId,
        string questName,
        string? questConcreteMap,
        QuestIndexObjectiveLeafDto leaf,
        HashSet<string> questItemTpls,
        Dictionary<string, string> enLocales,
        QuestAuditLocationSignalsDto signals,
        HashSet<string> scopedOverrides,
        HashSet<string> tokenOverrides,
        List<QuestAuditUnresolvedZoneDto> unresolvedZones,
        HashSet<string> seenUnresolvedKeys)
    {
        var leafMap = ResolveLeafExplicitMap(leaf.LocationId) ?? questConcreteMap;
        var hasScopedOverride = scopedOverrides.Contains($"{questId}:{leaf.ConditionId}");
        var objectiveText = TryResolveConditionText(leaf, enLocales);
        var hasLocaleHint = MapLocaleTextMatcher.TryMatchSingleCanonicalMap(objectiveText, out _);

        void ConsiderToken(string token, string zoneType, bool isQuestItem, bool checkExtractSignals, bool checkQuestItemSignals)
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

            if (checkQuestItemSignals && signals.QuestItemTplToMaps.ContainsKey(trimmed))
            {
                return;
            }

            var dedupKey = $"{trimmed}|{questId}|{leaf.ConditionId}";
            if (seenUnresolvedKeys.Add(dedupKey))
            {
                unresolvedZones.Add(new QuestAuditUnresolvedZoneDto(
                    ZoneId: trimmed,
                    ZoneType: zoneType,
                    IsQuestItem: isQuestItem,
                    QuestId: questId,
                    QuestName: questName,
                    ConditionId: leaf.ConditionId));
            }
        }

        var derivedZoneType = DeriveZoneTypeFromConditionType(leaf.ConditionType);

        if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
        {
            var zoneType = string.Equals(derivedZoneType, "unknown", StringComparison.OrdinalIgnoreCase)
                ? "zone"
                : derivedZoneType;
            ConsiderToken(leaf.ZoneId, zoneType, isQuestItem: false, checkExtractSignals: false, checkQuestItemSignals: false);
        }

        if (!string.IsNullOrWhiteSpace(leaf.ExitName))
        {
            ConsiderToken(leaf.ExitName, "extract", isQuestItem: false, checkExtractSignals: true, checkQuestItemSignals: false);
        }

        if (string.Equals(leaf.ConditionType, "VisitPlace", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(leaf.Target))
        {
            ConsiderToken(leaf.Target, "visit", isQuestItem: false, checkExtractSignals: false, checkQuestItemSignals: false);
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
                if (!string.IsNullOrWhiteSpace(tpl) && questItemTpls.Contains(tpl))
                {
                    ConsiderToken(tpl, "item", isQuestItem: true, checkExtractSignals: false, checkQuestItemSignals: true);
                }
            }
        }
    }

    private static string? TryResolveConditionText(QuestIndexObjectiveLeafDto leaf, Dictionary<string, string> enLocales)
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

    private static QuestAuditLocationSignalsDto HarvestLocationSignals(
        string dbPath,
        HashSet<string> questItemTpls,
        HashSet<string> concreteMapsSeen)
    {
        var extractSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var bossSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var itemSets = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        var locationsRoot = Path.Combine(dbPath, "locations");
        if (!Directory.Exists(locationsRoot))
        {
            return new QuestAuditLocationSignalsDto(Freeze(extractSets), Freeze(bossSets), Freeze(itemSets));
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
            HarvestAllExtractsFile(Path.Combine(dir, "allExtracts.json"), mapId, extractSets);
            HarvestBossSpawns(root, mapId, bossSets);
            HarvestLooseLootQuestItems(Path.Combine(dir, "looseLoot.json"), mapId, questItemTpls, itemSets);
        }

        return new QuestAuditLocationSignalsDto(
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
            var exitName = TryGetString(exitObj, "Name");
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

    private static void HarvestLooseLootQuestItems(
        string looseLootPath,
        string mapId,
        HashSet<string> questItemTpls,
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

        ScanSpawnpointsProperty(root, "spawnpoints", mapId, questItemTpls, itemSets);
        ScanSpawnpointsProperty(root, "spawnpointsForced", mapId, questItemTpls, itemSets);
    }

    private static void ScanSpawnpointsProperty(
        JsonElement root,
        string propertyName,
        string mapId,
        HashSet<string> questItemTpls,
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
                if (!string.IsNullOrWhiteSpace(tpl) && questItemTpls.Contains(tpl))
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

    private static HashSet<string> LoadQuestItemTpls(string dbPath)
    {
        var questItemTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var itemsPath = Path.Combine(dbPath, "templates", "items.json");
        if (!File.Exists(itemsPath))
        {
            return questItemTpls;
        }

        using var doc = ParseJsonFile(itemsPath);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return questItemTpls;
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
                questItemTpls.Add(itemProp.Name.Trim());
            }
        }

        return questItemTpls;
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

    private static HashSet<string> CollectKnownEventQuestIds(string fullDbPath, EventQuestCatalogFileDto? catalog)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog is not null)
        {
            foreach (var gate in catalog.AdditionalGates)
            {
                if (!string.IsNullOrWhiteSpace(gate.QuestId))
                {
                    ids.Add(gate.QuestId.Trim());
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
                         catalog.HalloweenQuestIds,
                         catalog.ChristmasQuestIds,
                         catalog.GeneralQuestIds,
                         catalog.MortarStrikesQuestIds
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

        var questConfigPath = Path.GetFullPath(Path.Combine(fullDbPath, "..", "configs", "quest.json"));
        if (File.Exists(questConfigPath))
        {
            using var questConfigDoc = ParseJsonFile(questConfigPath);
            if (TryGetObject(questConfigDoc.RootElement, "eventQuests", out var eventQuestsObj))
            {
                foreach (var prop in eventQuestsObj.EnumerateObject())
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

    private static void ExpandEventQuestClosure(JsonElement questsRoot, HashSet<string> knownEventQuestIds)
    {
        if (knownEventQuestIds.Count == 0)
        {
            return;
        }

        var dependentsByPrerequisiteId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (fallbackKey, questObj) in EnumerateQuests(questsRoot))
        {
            var questId = (TryGetString(questObj, "_id")
                ?? TryGetString(questObj, "id")
                ?? fallbackKey)?.Trim();
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            if (!TryGetObject(questObj, "conditions", out var conditionsObj)
                || !TryGetArray(conditionsObj, "AvailableForStart", out var startArray))
            {
                continue;
            }

            CollectStartQuestPrerequisites(startArray, questId, dependentsByPrerequisiteId);
        }

        var pending = new Stack<string>(knownEventQuestIds);
        while (pending.Count > 0)
        {
            var currentQuestId = pending.Pop();
            if (!dependentsByPrerequisiteId.TryGetValue(currentQuestId, out var dependents))
            {
                continue;
            }

            foreach (var dependentQuestId in dependents)
            {
                if (knownEventQuestIds.Add(dependentQuestId))
                {
                    pending.Push(dependentQuestId);
                }
            }
        }
    }

    private static void CollectStartQuestPrerequisites(
        JsonElement element,
        string dependentQuestId,
        Dictionary<string, HashSet<string>> dependentsByPrerequisiteId)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var conditionType = TryGetString(element, "conditionType");
            if (string.Equals(conditionType?.Trim(), "Quest", StringComparison.OrdinalIgnoreCase)
                && element.TryGetProperty("target", out var targetProp))
            {
                if (targetProp.ValueKind == JsonValueKind.String)
                {
                    AddPrerequisiteEdge(targetProp.GetString(), dependentQuestId, dependentsByPrerequisiteId);
                }
                else if (targetProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var targetItem in targetProp.EnumerateArray())
                    {
                        if (targetItem.ValueKind == JsonValueKind.String)
                        {
                            AddPrerequisiteEdge(targetItem.GetString(), dependentQuestId, dependentsByPrerequisiteId);
                        }
                    }
                }
            }

            foreach (var prop in element.EnumerateObject())
            {
                CollectStartQuestPrerequisites(prop.Value, dependentQuestId, dependentsByPrerequisiteId);
            }

            return;
        }

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectStartQuestPrerequisites(item, dependentQuestId, dependentsByPrerequisiteId);
            }
        }
    }

    private static void AddPrerequisiteEdge(
        string? prerequisiteQuestId,
        string dependentQuestId,
        Dictionary<string, HashSet<string>> dependentsByPrerequisiteId)
    {
        var trimmed = prerequisiteQuestId?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return;
        }

        if (!dependentsByPrerequisiteId.TryGetValue(trimmed, out var dependents))
        {
            dependents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dependentsByPrerequisiteId[trimmed] = dependents;
        }

        dependents.Add(dependentQuestId);
    }

    private static void InspectRewards(JsonElement questObj, Dictionary<string, int> unknownRewardTypes)
    {
        if (!TryGetObject(questObj, "rewards", out var rewardsObj))
        {
            return;
        }

        foreach (var phaseProp in rewardsObj.EnumerateObject())
        {
            if (phaseProp.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var reward in phaseProp.Value.EnumerateArray())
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
        string questId,
        string questName,
        JsonElement questObj,
        HashSet<string> knownEventQuestIds,
        List<QuestAuditEventCandidateDto> candidates)
    {
        if (knownEventQuestIds.Contains(questId))
        {
            return;
        }

        var questType = TryGetString(questObj, "type");
        var internalName = TryGetString(questObj, "QuestName") ?? string.Empty;

        if (string.Equals(questType, "Event", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new QuestAuditEventCandidateDto(questId, questName, "Quest type is 'Event'"));
            return;
        }

        var combined = $"{internalName} {questName}";
        if (combined.Contains("halloween", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("christmas", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("mortar", StringComparison.OrdinalIgnoreCase)
            || combined.Contains("event", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(new QuestAuditEventCandidateDto(questId, questName, "Name contains event-related keyword"));
        }
    }

    private static string? ResolveConcreteMapId(string? rawLocation)
    {
        if (string.IsNullOrWhiteSpace(rawLocation))
        {
            return null;
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(rawLocation.Trim());
        if (canonical is null)
        {
            return null;
        }

        return s_concreteRaidMapIds.Contains(canonical) ? canonical : null;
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

    private static string ResolveQuestTitle(string questId, JsonElement questObj, Dictionary<string, string> enLocales)
    {
        if (enLocales.TryGetValue($"{questId} name", out var localized) && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        var nameKey = TryGetString(questObj, "name");
        if (!string.IsNullOrWhiteSpace(nameKey) && enLocales.TryGetValue(nameKey.Trim(), out var byKey))
        {
            return byKey;
        }

        return TryGetString(questObj, "QuestName") ?? nameKey ?? questId;
    }

    private static IEnumerable<(string? Key, JsonElement Quest)> EnumerateQuests(JsonElement root)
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
