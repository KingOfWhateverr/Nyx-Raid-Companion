using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Offline analyzer for an SPT server database folder.
/// Derives deterministic map/zone mappings and generates a compatibility report
/// without depending on SPT runtime assemblies.
/// </summary>
public static class QuestDatabaseAuditAnalyzer
{
    private static readonly ISet<string> ConcreteRaidMapIds = new HashSet<string>(
        MapIdentityRegistry.CanonicalIdsInUiOrder,
        StringComparer.OrdinalIgnoreCase);

    private static readonly ISet<string> KnownRewardTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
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
        "Skill",
        "TraderStanding",
        "TraderStandingRestore",
        "TraderUnlock",
        "WebPromoCode",
    };

    public static QuestDatabaseAuditResult Analyze(
        string databasePath,
        QuestZoneCatalogFileDto? baselineCatalog = null,
        QuestZoneCatalogFileDto? overridesCatalog = null,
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

        var autoDerived = new QuestZoneCatalogFileDto { Version = 6 };
        var concreteMapsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        HarvestLocations(fullDbPath, autoDerived, concreteMapsSeen);
        var questItemTpls = LoadQuestItemTpls(fullDbPath);
        var enLocales = LoadEnglishLocales(fullDbPath);
        var knownEventQuestIds = CollectKnownEventQuestIds(eventCatalog);

        var questsPath = Path.Combine(fullDbPath, "templates", "quests.json");
        if (!File.Exists(questsPath))
        {
            throw new FileNotFoundException($"SPT quests database not found at '{questsPath}'.", questsPath);
        }

        var unknownConditionTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unknownRewardTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var conditionErrors = new List<QuestAuditConditionErrorDto>();
        var eventCandidates = new List<QuestAuditEventCandidateDto>();
        var candidateZoneRefs = new List<ZoneReference>();
        var dbQuestIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using (var questsDoc = ParseJsonFile(questsPath))
        {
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
                var questConcreteMap = ResolveConcreteMapId(
                    TryGetString(questObj, "location"));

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
                        var leafMap = ResolveConcreteMapId(leaf.LocationId) ?? questConcreteMap;
                        var derivedZoneType = DeriveZoneTypeFromConditionType(leaf.ConditionType);

                        if (!string.IsNullOrWhiteSpace(leaf.ZoneId))
                        {
                            var zoneToken = leaf.ZoneId.Trim();
                            var zoneType = string.Equals(derivedZoneType, "unknown", StringComparison.OrdinalIgnoreCase)
                                ? "zone"
                                : derivedZoneType;
                            RegisterZoneRef(
                                autoDerived,
                                candidateZoneRefs,
                                zoneToken,
                                zoneType,
                                isQuestItem: false,
                                questId,
                                questName,
                                leaf.ConditionId,
                                leafMap);
                        }

                        if (!string.IsNullOrWhiteSpace(leaf.ExitName))
                        {
                            RegisterZoneRef(
                                autoDerived,
                                candidateZoneRefs,
                                leaf.ExitName.Trim(),
                                "extract",
                                isQuestItem: false,
                                questId,
                                questName,
                                leaf.ConditionId,
                                leafMap);
                        }

                        if (string.Equals(leaf.ConditionType, "VisitPlace", StringComparison.OrdinalIgnoreCase)
                            && !string.IsNullOrWhiteSpace(leaf.Target))
                        {
                            RegisterZoneRef(
                                autoDerived,
                                candidateZoneRefs,
                                leaf.Target.Trim(),
                                "visit",
                                isQuestItem: false,
                                questId,
                                questName,
                                leaf.ConditionId,
                                leafMap);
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

                                var tpl = req.TargetItemTpls[0];
                                if (!string.IsNullOrWhiteSpace(tpl) && questItemTpls.Contains(tpl.Trim()))
                                {
                                    RegisterZoneRef(
                                        autoDerived,
                                        candidateZoneRefs,
                                        tpl.Trim(),
                                        "item",
                                        isQuestItem: true,
                                        questId,
                                        questName,
                                        leaf.ConditionId,
                                        leafMap);
                                }
                            }
                        }
                    }
                }
            }
        }

        var baselinePlusAuto = QuestZoneCatalogMerger.Merge(baselineCatalog, autoDerived);
        var merged = QuestZoneCatalogMerger.Merge(baselinePlusAuto, overridesCatalog);

        var mappedZoneIds = QuestZoneCatalogMerger.CollectAllMappedZoneIds(merged);
        var unresolvedZones = new List<QuestAuditUnresolvedZoneDto>();
        var seenUnresolvedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var zoneRef in candidateZoneRefs)
        {
            if (mappedZoneIds.Contains(zoneRef.ZoneId))
            {
                continue;
            }

            var dedupKey = $"{zoneRef.ZoneId}|{zoneRef.QuestId}|{zoneRef.ConditionId}";
            if (seenUnresolvedKeys.Add(dedupKey))
            {
                unresolvedZones.Add(new QuestAuditUnresolvedZoneDto(
                    ZoneId: zoneRef.ZoneId,
                    ZoneType: zoneRef.ZoneType,
                    IsQuestItem: zoneRef.IsQuestItem,
                    QuestId: zoneRef.QuestId,
                    QuestName: zoneRef.QuestName,
                    ConditionId: zoneRef.ConditionId));
            }
        }

        var baselineQuestIds = QuestZoneCatalogMerger.CollectReferencedQuestIds(baselineCatalog);
        var addedQuestIds = baselineQuestIds.Count == 0
            ? Array.Empty<string>()
            : dbQuestIds
                .Where(id => !baselineQuestIds.Contains(id))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        var removedQuestIds = baselineQuestIds.Count == 0
            ? Array.Empty<string>()
            : baselineQuestIds
                .Where(id => !dbQuestIds.Contains(id))
                .OrderBy(id => id, StringComparer.OrdinalIgnoreCase)
                .ToArray();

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
            AutoDerivedZoneCount: QuestZoneCatalogMerger.CollectAllMappedZoneIds(autoDerived).Count,
            MergedZoneCount: mappedZoneIds.Count,
            UnresolvedZoneCount: orderedUnresolved.Count,
            UnknownConditionTypes: sortedUnknownConditions,
            ConditionDataErrors: conditionErrors
                .OrderBy(e => e.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            UnknownRewardTypes: sortedUnknownRewards,
            UnresolvedZones: orderedUnresolved,
            AddedQuestIds: addedQuestIds,
            RemovedQuestIds: removedQuestIds,
            UnclassifiedEventCandidates: eventCandidates
                .OrderBy(e => e.QuestId, StringComparer.OrdinalIgnoreCase)
                .ToList());

        return new QuestDatabaseAuditResult(
            Report: report,
            AutoDerivedCatalog: QuestZoneCatalogMerger.Merge(autoDerived, null),
            MergedCatalog: merged);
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
        sb.Append("- Auto-derived zone entries: **").Append(report.AutoDerivedZoneCount).AppendLine("**");
        sb.Append("- Merged mapped zones: **").Append(report.MergedZoneCount).AppendLine("**");
        sb.Append("- Unresolved zone occurrences: **").Append(report.UnresolvedZoneCount).AppendLine("**");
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
        sb.AppendLine("## Unresolved Zones");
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

        sb.AppendLine();
        sb.AppendLine("## Quest ID Diff vs Baseline");
        sb.AppendLine();
        sb.Append("- Added quests not referenced in baseline: **").Append(report.AddedQuestIds.Count).AppendLine("**");
        sb.Append("- Baseline quest IDs absent from DB: **").Append(report.RemovedQuestIds.Count).AppendLine("**");

        return sb.ToString();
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

    private static void HarvestLocations(
        string dbPath,
        QuestZoneCatalogFileDto autoDerived,
        HashSet<string> concreteMapsSeen)
    {
        var locationsRoot = Path.Combine(dbPath, "locations");
        if (!Directory.Exists(locationsRoot))
        {
            return;
        }

        foreach (var dir in Directory.GetDirectories(locationsRoot))
        {
            var baseJsonPath = Path.Combine(dir, "base.json");
            if (!File.Exists(baseJsonPath))
            {
                continue;
            }

            var dirName = Path.GetFileName(dir);
            var mapId = ResolveConcreteMapId(dirName);
            if (mapId is null)
            {
                continue;
            }

            concreteMapsSeen.Add(mapId);

            using var doc = ParseJsonFile(baseJsonPath);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (TryGetArray(root, "exits", out var exitsArray))
            {
                foreach (var exitObj in exitsArray.EnumerateArray())
                {
                    var exitName = TryGetString(exitObj, "Name");
                    if (!string.IsNullOrWhiteSpace(exitName))
                    {
                        EnsureMapZoneEntry(autoDerived, mapId, "extract", exitName.Trim(), isQuestItem: false);
                    }
                }
            }

            if (TryGetArray(root, "BossLocationSpawn", out var bossArray))
            {
                foreach (var bossObj in bossArray.EnumerateArray())
                {
                    var bossName = TryGetString(bossObj, "BossName");
                    if (!string.IsNullOrWhiteSpace(bossName))
                    {
                        EnsureMapZoneEntry(autoDerived, mapId, "bot", bossName.Trim(), isQuestItem: false);
                    }

                    var escortType = TryGetString(bossObj, "BossEscortType");
                    if (!string.IsNullOrWhiteSpace(escortType))
                    {
                        EnsureMapZoneEntry(autoDerived, mapId, "bot", escortType.Trim(), isQuestItem: false);
                    }
                }
            }
        }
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

    private static HashSet<string> CollectKnownEventQuestIds(EventQuestCatalogFileDto? catalog)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (catalog is null)
        {
            return ids;
        }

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

        return ids;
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
                if (!KnownRewardTypes.Contains(trimmed))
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

    private static void RegisterZoneRef(
        QuestZoneCatalogFileDto autoDerived,
        List<ZoneReference> candidateZoneRefs,
        string zoneId,
        string zoneType,
        bool isQuestItem,
        string questId,
        string questName,
        string conditionId,
        string? concreteMapId)
    {
        candidateZoneRefs.Add(new ZoneReference(zoneId, zoneType, isQuestItem, questId, questName, conditionId));

        if (concreteMapId is null)
        {
            return;
        }

        var zone = EnsureMapZoneEntry(autoDerived, concreteMapId, zoneType, zoneId, isQuestItem);
        zone.Quests ??= new Dictionary<string, Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>>(
            StringComparer.OrdinalIgnoreCase);

        if (!zone.Quests.TryGetValue(questId, out var condMap))
        {
            condMap = new Dictionary<string, QuestZoneCatalogFileConditionOccurrenceDto>(StringComparer.OrdinalIgnoreCase);
            zone.Quests[questId] = condMap;
        }

        condMap[conditionId] = new QuestZoneCatalogFileConditionOccurrenceDto
        {
            ConditionId = conditionId
        };
    }

    private static QuestZoneCatalogFileZoneDto EnsureMapZoneEntry(
        QuestZoneCatalogFileDto catalog,
        string mapId,
        string zoneType,
        string zoneId,
        bool isQuestItem)
    {
        if (!catalog.Maps.TryGetValue(mapId, out var mapDto))
        {
            mapDto = new QuestZoneCatalogFileMapDto();
            catalog.Maps[mapId] = mapDto;
        }

        if (!mapDto.TryGetValue(zoneType, out var bucket))
        {
            bucket = new Dictionary<string, QuestZoneCatalogFileZoneDto>(StringComparer.OrdinalIgnoreCase);
            mapDto[zoneType] = bucket;
        }

        if (!bucket.TryGetValue(zoneId, out var zoneDto))
        {
            zoneDto = new QuestZoneCatalogFileZoneDto
            {
                QuestItem = isQuestItem ? true : null
            };
            bucket[zoneId] = zoneDto;
        }
        else if (isQuestItem)
        {
            zoneDto.QuestItem = true;
        }

        return zoneDto;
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

        return ConcreteRaidMapIds.Contains(canonical) ? canonical : null;
    }

    private static string DeriveZoneTypeFromConditionType(string? conditionType)
    {
        if (string.IsNullOrWhiteSpace(conditionType))
        {
            return "unknown";
        }

        return conditionType.Trim() switch
        {
            "PlaceBeacon" or "LeaveItemAtLocation" or "PlaceItem" => "item",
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

    private readonly record struct ZoneReference(
        string ZoneId,
        string ZoneType,
        bool IsQuestItem,
        string QuestId,
        string QuestName,
        string ConditionId);
}
