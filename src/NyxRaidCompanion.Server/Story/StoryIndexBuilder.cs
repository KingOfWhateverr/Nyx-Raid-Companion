using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Core.Traders;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryIndexBuilder(StoryLocalizationResolver locale, StoryDialogueAndEvidenceAnalyzer analyzer,
 StoryAdvisoriesCatalog advisories, TaskIndexRewardExtractor? rewards = null, MapLocaleResolver? mapLocale = null, ObjectiveMapAssigner? mapAssigner = null)
{
    internal StoryIndexResponseDto Build(StoryData data)
    {
        var chapters = data.Main.Rows("chapters").Select(row => row.Str("ChapterId")).Where(data.Tasks.ContainsKey).ToArray();
        var story = chapters.SelectMany(id => data.Tasks[id].Field("conditions").Rows("AvailableForFinish"))
            .Select(edge => edge.FirstTarget()).Concat(chapters).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var endings = data.Endings.Rows("elements").Select(BuildEnding).ToArray();
        var endingByFinaleStep = endings
            .Where(ending => !string.IsNullOrWhiteSpace(ending.FinaleStepId))
            .GroupBy(ending => ending.FinaleStepId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Title, StringComparer.OrdinalIgnoreCase);
        var context = new BuildContext(data, story, IndexAdvisories(), endingByFinaleStep);
        var built = chapters.Select((chapter, order) => BuildChapter(context, chapter, order)).ToArray();
        var (catalog, tapes, forks) = analyzer.Analyze(data, built, advisories.Entries);
        AddSideTaskUnlocks(context);
        AddBatyaImpacts(context, built);
        var linked = LinkEvidence(built, catalog, forks);
        var dto = new StoryIndexResponseDto(RaidBoardVersions.ApiVersion, "", locale.Locale, default, linked, endings,
            catalog, tapes, forks, context.Impacts, context.Traders, context.Maps, advisories.Entries);
        return dto with { StoryIndexVersion = StoryIndexProvider.Version(dto), GeneratedAtUtc = DateTimeOffset.UtcNow };
    }

    private sealed record BuildContext(
        StoryData Data,
        HashSet<string> StoryIds,
        Dictionary<string, string[]> AdvisoriesByStep,
        Dictionary<string, string> EndingByFinaleStep)
    {
        internal HashSet<string> TapeIds { get; } = Data.Tapes.Select(tape => tape.Str("id")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        internal HashSet<string> Groups { get; } = Data.Groups.Select(group => group.Str("id")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        internal List<StorySideTaskImpactDto> Impacts { get; } = [];
        internal List<StoryTraderUnlockDto> Traders { get; } = [];
        internal List<StoryLocationUnlockDto> Maps { get; } = [];
    }

    private Dictionary<string, string[]> IndexAdvisories()
    {
        return advisories.Entries
            .SelectMany(advisory => advisory.StepIds.Distinct().Select(stepId => (stepId, advisory.AdvisoryId)))
            .GroupBy(entry => entry.stepId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.AdvisoryId).ToArray(), StringComparer.Ordinal);
    }

    private string Name(BuildContext context, string id) => locale.Text(id + " name", context.Data.Tasks.GetValueOrDefault(id), locale.Text(id + " Name", fallback: id));
    private string Trader(string id) => TraderIdentityRegistry.IsPlayerSelfTrader(id) ? "" : locale.Text(id + " Nickname", fallback: id);

    private MapRefDto? ResolveMap(BuildContext context, string? raw, MapSource source = MapSource.LocationId)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Equals("any", StringComparison.OrdinalIgnoreCase)) return null;
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(trimmed);
        if (canonical == null) return null;
        var bucket = RaidBoardUiMetadataHelper.NormalizeMapBucketId(canonical) ?? canonical;
        var display = mapLocale?.GetDisplayName(bucket);
        if (string.IsNullOrWhiteSpace(display) || string.Equals(display, bucket, StringComparison.OrdinalIgnoreCase))
            display = EnglishFallbacks.TryGetMapName(bucket, out var english) ? english : Name(context, trimmed);
        return new MapRefDto(bucket, display, source);
    }

    private MapRefDto? Combine(BuildContext context, IEnumerable<MapRefDto?> candidates)
    {
        var maps = candidates.OfType<MapRefDto>()
            .SelectMany(candidate => candidate.Ids == null ? new[] { candidate } : candidate.Ids.Select(id => ResolveMap(context, id, MapSource.Target)))
            .OfType<MapRefDto>().DistinctBy(candidate => candidate.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        return maps.Length switch
        {
            0 => null,
            1 => maps[0],
            _ => new(null, null, MapSource.MultipleMaps, maps.Select(candidate => candidate.Id!).ToArray(), maps.Select(candidate => candidate.Name!).ToArray())
        };
    }

    private static bool IsNonMapConditionType(string conditionType)
        => conditionType is "HandoverItem" or "TraderStanding" or "HideoutArea" or "GlobalVariableValue" or "Quest" or "HasItem";

    private static bool IsShorelineTerminalEntry(string conditionType, string text)
        => conditionType == "LocationTrigger"
            || text.Contains("entrance pathway", StringComparison.OrdinalIgnoreCase)
            || text.Contains("intercom", StringComparison.OrdinalIgnoreCase);

    private MapRefDto? ResolveConditionMap(BuildContext context, string taskId, JsonElement condition, string text, MapRefDto? taskMap)
    {
        var conditionType = condition.Str("conditionType");
        var children = condition.Field("counter").Rows("conditions");
        var locations = children.Prepend(condition).Where(conditionNode => conditionNode.Str("conditionType") is "Location" or "ExitStatus");
        var explicitMap = Combine(context, locations.SelectMany(conditionNode => conditionNode.Targets()).Select(targetValue => ResolveMap(context, targetValue.ToString(), MapSource.Target)));

        // The four Terminal finale steps use Shoreline on the quest root for the entry intercom,
        // while all interior objectives happen inside Terminal (and HasItem rows are loadout prep).
        if (StorylineIds.IsTerminalFinaleStep(taskId))
        {
            if (conditionType == "HasItem") return null;
            if (explicitMap != null) return explicitMap;
            return IsShorelineTerminalEntry(conditionType, text)
                ? taskMap
                : ResolveMap(context, "terminal", MapSource.RuleBased) ?? taskMap;
        }

        if (explicitMap != null) return explicitMap;
        if (IsNonMapConditionType(conditionType)) return null;

        // Shoreline-to-Terminal entrance checks mention "Terminal" in their text, which would
        // otherwise trigger the Terminal locale hint instead of keeping them on Shoreline.
        if (string.Equals(taskMap?.Id, "shoreline", StringComparison.OrdinalIgnoreCase)
            && IsShorelineTerminalEntry(conditionType, text))
        {
            return taskMap;
        }

        var isItemSearch = conditionType is "FindItem" or "CollectItem";
        if (mapAssigner == null) return isItemSearch ? null : taskMap;

        var candidates = new List<MapRefDto?>();
        foreach (var node in children.Prepend(condition))
        {
            var type = node.Str("conditionType");
            var target = Empty(node.FirstTarget());
            var zones = node.Rows("zoneIds").Select(zoneValue => zoneValue.ToString()).DefaultIfEmpty(node.Str("zoneId"));
            foreach (var zone in zones)
            {
                var zoneId = Empty(zone);
                if (type is "FindItem" or "CollectItem") zoneId ??= target;
                var visit = type is "VisitPlace" or "LocationTrigger" or "LaunchFlare";
                var leaf = new TaskIndexObjectiveLeafDto("", Empty(node.Str("id")) ?? condition.Str("id"), null, false,
                    type, 0, "", ZoneId: zoneId, Target: visit ? zoneId ?? target : target,
                    ExitName: Empty(node.Str("exitName")) ?? (type == "ExitStatus" ? target : null), ObjectiveText: text);
                var assigned = mapAssigner.ResolveMap(taskId, leaf, taskMap?.Id);
                if (assigned.Source == MapSource.RuleBased) return isItemSearch ? null : taskMap;
                if (assigned.Source is MapSource.Unresolved or MapSource.LocationId) continue;
                candidates.Add(assigned.Ids != null ? assigned : ResolveMap(context, assigned.Id, assigned.Source));
            }
        }

        var resolved = Combine(context, candidates)
            ?? ResolveMap(context, mapAssigner.TryResolveLocaleHint(text)?.Id, MapSource.LocaleHint);
        if (resolved != null) return resolved;
        // Generic any-map FindItem objectives (e.g. "Find any weapon in raid", "Obtain PMC dogtags")
        // should not inherit the quest root's map unless an item/zone/locale hint placed them there.
        return isItemSearch ? null : taskMap;
    }

    private static string CleanStepTitle(string title)
    {
        var trimmed = title.Trim();
        if (trimmed.StartsWith('"'))
        {
            const string marker = "\" - Objective:";
            var markerIndex = trimmed.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex > 0)
            {
                var cleaned = trimmed[(markerIndex + marker.Length)..].Trim();
                if (cleaned.Length > 0) return cleaned;
            }
        }

        return trimmed;
    }

    private StoryChapterDto BuildChapter(BuildContext context, string chapter, int order)
    {
        var root = context.Data.Tasks[chapter];
        var name = Name(context, chapter);
        var builtRaw = root.Field("conditions").Rows("AvailableForFinish")
            .Where(edge => context.Data.Tasks.GetValueOrDefault(edge.FirstTarget()).Field("conditions").ValueKind == JsonValueKind.Object)
            .DistinctBy(edge => edge.FirstTarget(), StringComparer.OrdinalIgnoreCase)
            .Select(edge => BuildStep(context, chapter, name, edge))
            .Where(step => step.Objectives.Count > 0)
            .Select((step, position) => step with { Order = position })
            .ToArray();

        // Second pass resolves sibling step titles for QuestCompleted/QuestFailed fail triggers
        // (BSG story steps often lack "<id> name" locale keys and derive titles from objectives).
        var stepTitleById = builtRaw.ToDictionary(step => step.StepId, step => step.Title, StringComparer.OrdinalIgnoreCase);
        var steps = builtRaw.Select(step =>
        {
            var conditions = context.Data.Tasks[step.StepId].Field("conditions");
            var failTriggers = conditions.Rows("Fail")
                .Where(condition => !(chapter == StorylineIds.TourChapter
                    && string.Equals(condition.Str("conditionType"), "GlobalVariableValue", StringComparison.Ordinal)))
                .Select(condition => BuildFailTrigger(context, chapter, name, step.StepId, condition, stepTitleById))
                .DistinctBy(trigger => (trigger.TriggerKind, trigger.Severity, trigger.Summary))
                .ToArray();
            return step with { FailTriggers = failTriggers };
        }).ToArray();

        return new(chapter, order, name, locale.Text(chapter + " description", root),
            context.Data.Notes.Count(note => note.Str("chapterId") == chapter), steps.Sum(step => step.FailTriggers.Count), [], steps);
    }

    private string ResolveFunctionalStoryTrader(string chapter, string rawTraderId, string title, StoryObjectiveDto[] objectives)
    {
        if (!string.Equals(chapter, StorylineIds.TicketChapter, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(rawTraderId, TraderIdentityRegistry.Prapor, StringComparison.OrdinalIgnoreCase))
        {
            return rawTraderId;
        }

        // BSG leaves Prapor as the default placeholder traderId on several non-Prapor steps in The Ticket.
        // Preserve Prapor whenever Prapor is actually referenced; otherwise infer the functional in-game trader.
        var combined = string.Join(" ", objectives.Select(o => $"{o.Text} {o.HintText}").Prepend(title));
        if (combined.Contains("Prapor", StringComparison.OrdinalIgnoreCase))
        {
            return rawTraderId;
        }

        var standingTarget = objectives.FirstOrDefault(o => o.ConditionType == "TraderStanding" && !string.IsNullOrWhiteSpace(o.TargetId))?.TargetId;
        if (!string.IsNullOrWhiteSpace(standingTarget))
        {
            return standingTarget;
        }

        if (combined.Contains("Kerman", StringComparison.OrdinalIgnoreCase))
        {
            return TraderIdentityRegistry.MrKerman;
        }

        if (combined.Contains("Mechanic", StringComparison.OrdinalIgnoreCase))
        {
            return TraderIdentityRegistry.Mechanic;
        }

        return string.Empty;
    }

    private StoryStepDto BuildStep(BuildContext context, string chapter, string name, JsonElement edge)
    {
        var id = edge.FirstTarget();
        var task = context.Data.Tasks[id];
        var conditions = task.Field("conditions");
        var trader = task.Str("traderId");
        var location = task.Str("location");
        var map = ResolveMap(context, location);
        var notes = new List<StoryNoteDto>();
        foreach (var stage in new[] { "Started", "Success", "Fail" })
        {
            AddNote(notes, task, task.Field("notes").Str(stage), stage);
        }
        var objectives = conditions.Rows("AvailableForFinish")
            .Select(condition => BuildObjective(context, chapter, name, id, task, map, notes, condition)).ToArray();
        var hasRaidFailCondition = conditions.Rows("Fail").Any(c => string.Equals(c.Str("conditionType"), "CounterCreator", StringComparison.Ordinal));
        if (StorylineIds.IsTerminalFinaleStep(id))
        {
            map = Combine(context, objectives.Select(objective => objective.Map).Prepend(map));
        }
        else if (objectives.Length > 0
            && !hasRaidFailCondition
            && objectives.All(objective => objective.Map == null && IsNonMapConditionType(objective.ConditionType))
            && !string.Equals(trader, TraderIdentityRegistry.Lightkeeper, StringComparison.OrdinalIgnoreCase))
        {
            map = null;
        }
        else
        {
            map ??= Combine(context, objectives.Select(objective => objective.Map));
        }
        var finisher = edge.Flag("isFinisher");
        var fallbackObjectiveTitle = objectives.FirstOrDefault(objective =>
                objective.Text != objective.TargetId
                && !string.Equals(objective.Text, "Complete the linked task", StringComparison.Ordinal)
                && !string.Equals(objective.Text, "Complete the required story step", StringComparison.Ordinal))?.Text
            ?? objectives.FirstOrDefault(objective => objective.Text != objective.TargetId)?.Text
            ?? name;
        var title = CleanStepTitle(locale.Text(id + " name", task, fallbackObjectiveTitle));
        if (finisher
            && context.EndingByFinaleStep.TryGetValue(id, out var endingTitle)
            && title.StartsWith("Arrive at the entrance pathway", StringComparison.OrdinalIgnoreCase))
        {
            title = $"Terminal Escape — {endingTitle} Route";
        }
        trader = ResolveFunctionalStoryTrader(chapter, trader, title, objectives);
        AddRewards(context, task, chapter, name, id, title);
        var optional = !finisher && (id is StorylineIds.OptionalBogatyrResearch or StorylineIds.OptionalTaranResearch
            || edge.Flag("isOptional") || objectives.Any(objective => objective.Text.Contains("(Optional)", StringComparison.OrdinalIgnoreCase)));
        var requirements = conditions.Rows("AvailableForStart").Select(condition =>
        {
            var objective = BuildObjective(context, chapter, name, id, task, map, notes, condition);
            var type = objective.ConditionType;
            return new TaskStartRequirementDto(type, Empty(condition.Str("compareMethod")), condition.Number("value"), type == "Quest" ? objective.TargetId : null,
                type.StartsWith("Trader", StringComparison.Ordinal) ? objective.TargetId : null,
                condition.Rows("status").Where(value => value.ValueKind == JsonValueKind.Number).Select(value => value.GetInt32()).ToArray(),
                TargetId: objective.TargetId, Label: objective.TargetName);
        }).ToArray();
        return new(id, 0, chapter, trader, Trader(trader), map, finisher,
            task.Flag("notDisplayedQuest") || task.Flag("secretQuest"), optional, title, objectives, requirements,
            [], notes, null,
            context.AdvisoriesByStep.GetValueOrDefault(id) ?? []);
    }

    private void AddNote(List<StoryNoteDto> notes, JsonElement task, string key, string stage, string? condition = null)
    {
        if (key.Length != 0) notes.Add(new(key, stage, condition, locale.Text(key + " questNoteText", task)));
    }

    private static bool IsSideCondition(BuildContext context, JsonElement condition)
    {
        if (condition.Str("conditionType") != "Quest") return false;
        var target = condition.FirstTarget();
        return context.Data.Tasks.TryGetValue(target, out var task)
            && !context.StoryIds.Contains(target) && !task.Flag("notDisplayedQuest");
    }

    private static bool IsHexObjectId(string value)
        => value.Length == 24 && value.All(static ch => Uri.IsHexDigit(ch));

    private StoryObjectiveDto BuildObjective(BuildContext context, string chapter, string name, string id,
JsonElement task, MapRefDto? map, List<StoryNoteDto> notes, JsonElement condition)
    {
        var conditionId = condition.Str("id");
        var type = condition.Str("conditionType");
        var targets = condition.Targets().Select(template => template.ToString()).Where(template => !string.IsNullOrWhiteSpace(template)).ToArray();
        var target = Empty(condition.FirstTarget());
        var count = Math.Max(1, condition.Number("value", 1));
        var note = condition.Str("questNoteId");
        AddNote(notes, task, note, "Condition", conditionId);
        var items = type is "HandoverItem" or "FindItem" or "LeaveItemAtLocation" or "PlaceBeacon" or "CompletableItem";
        string? label = null;
        if (target != null)
        {
            var resolved = type == "TraderStanding" ? Trader(target) : Name(context, target);
            if (!string.Equals(resolved, target, StringComparison.OrdinalIgnoreCase) || !IsHexObjectId(target))
            {
                label = resolved;
            }
        }
        var fallbackText = type switch
        {
            "Quest" => "Complete the linked task",
            "GlobalVariableValue" => "Complete the required story step",
            _ => type,
        };
        var text = locale.Text(conditionId, task, label ?? fallbackText);
        var objectiveMap = ResolveConditionMap(context, id, condition, text, map);
        var compareMethod = Empty(condition.Str("compareMethod"));
        var showCounter = condition.Field("showCounter").ValueKind != JsonValueKind.False;
        var isOptional = condition.Field("isNecessary").ValueKind == JsonValueKind.False;
        int[]? requiredStatuses = null;
        if (type == "Quest")
        {
            var statuses = condition.Rows("status")
                .Where(value => value.ValueKind == JsonValueKind.Number)
                .Select(value => value.GetInt32())
                .Distinct()
                .ToArray();
            if (statuses.Length > 0) requiredStatuses = statuses;
        }
        var visRows = condition.Rows("visibilityConditions").ToArray();
        if (visRows.Length == 0) visRows = condition.Field("props").Rows("visibilityConditions").ToArray();
        var visibilityConditionIds = visRows
            .Where(row => string.Equals(row.Str("conditionType"), "CompleteCondition", StringComparison.OrdinalIgnoreCase))
            .Select(row => row.FirstTarget())
            .Where(visTarget => !string.IsNullOrWhiteSpace(visTarget))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (IsSideCondition(context, condition))
            context.Impacts.Add(new(target!, label ?? target!, "RequiredForStory", "Info", chapter, name, id, [], $"{label ?? target!} affects access to {name}."));
        return new(conditionId, type, text, locale.Text(conditionId + "_hint", task), target, label, count, type == "CompletableItem", target != null && context.TapeIds.Contains(target),
        target != null && context.Groups.Contains(target) ? target : null, Empty(note), Empty(condition.Str("parentId")), objectiveMap,
        items && targets.Length > 0 ? [new(targets, targets.Select(template => Name(context, template)).ToArray(), (int)count, condition.Flag("onlyFoundInRaid"), targets.Length == 1 ? "Exact" : "AnyOf")] : [],
        CompareMethod: compareMethod,
        ShowCounter: showCounter,
        IsOptional: isOptional,
        RequiredStatuses: requiredStatuses,
        VisibilityConditionIds: visibilityConditionIds.Length > 0 ? visibilityConditionIds : null);
    }

    private StoryFailTriggerDto BuildFailTrigger(
        BuildContext context,
        string chapter,
        string name,
        string id,
        JsonElement condition,
        IReadOnlyDictionary<string, string> stepTitleById)
    {
        var target = condition.FirstTarget();
        var label = Name(context, target);
        if (label == target && target.Length != 0)
        {
            label = stepTitleById.TryGetValue(target, out var siblingTitle) && !string.IsNullOrWhiteSpace(siblingTitle)
                ? siblingTitle
                : "the linked step";
        }
        var failed = condition.Rows("status").Any(status => status.ToString() is "5" or "Fail" or "Failed");
        var side = IsSideCondition(context, condition);
        var trustState = StorylineIds.IsLightkeeperTrustStateTarget(target);
        var trust = trustState || target is StorylineIds.MakeAmends or StorylineIds.MakeAmendsAlternate;
        var savior = target is StorylineIds.SkierTask or StorylineIds.DriverReputation;
        string[] affected = savior ? [StorylineIds.Savior] : [];
        var kind = condition.Str("conditionType") switch
        {
            "Quest" when trust => "LightkeeperTrust",
            "Quest" when side => "SideTaskConflict",
            "Quest" => failed ? "QuestFailed" : "QuestCompleted",
            "GlobalVariableValue" => "VariableChoice",
            "CounterCreator" => condition.Field("counter").Rows("conditions").Any(entry => entry.Str("conditionType") == "Kills") ? "KillForbiddenTarget" : "RaidExitFail",
            _ => "Other"
        };
        var severity = kind switch
        {
            _ when savior => "EndingLockout",
            "RaidExitFail" when id == StorylineIds.RfidDevice => "Penalty",
            "RaidExitFail" => "ResetAttempt",
            _ => "BranchCancel"
        };
        var summary = kind switch
        {
            "KillForbiddenTarget" => "Killing a Scav fails this step.",
            "RaidExitFail" => severity == "Penalty" ? "Two unsuccessful runs trigger a penalty." : "An unsuccessful raid resets this attempt.",
            "VariableChoice" => "Choosing the alternate option closes this branch.",
            "LightkeeperTrust" when trustState => $"Losing Lightkeeper's trust closes this step in {name}.",
            "Other" => "This condition can close the branch.",
            _ => $"{(failed ? "Failing" : "Completing")} {label} closes this step in {name}."
        };
        if (side)
            context.Impacts.Add(new(target, label, "FailsStoryStep", savior || trust ? "Critical" : "Warning", chapter, name, id, affected, summary));
        return new(condition.Str("id"), kind, severity, id, Empty(target), Empty(label), summary, affected, []);
    }

    private void AddRewards(BuildContext context, JsonElement task, string chapter, string name, string id, string title)
    {
        foreach (var reward in task.Field("rewards").Rows("Success"))
        {
            var target = reward.FirstTarget();
            if (reward.Str("type") == "TraderUnlock") context.Traders.Add(new(target, Trader(target), chapter, name, id, title));
            if (reward.Str("type") == "LocationUnlock")
            {
                var unlockedMap = ResolveMap(context, target);
                context.Maps.Add(new(unlockedMap?.Id ?? target, unlockedMap?.Name ?? Name(context, target), "StoryStep", chapter, id, title));
            }
        }
    }

    private void AddSideTaskUnlocks(BuildContext context)
    {
        foreach (var (id, task) in context.Data.Tasks.Where(entry => !context.StoryIds.Contains(entry.Key)))
        {
            foreach (var reward in task.Field("rewards").Rows("Success").Where(reward => reward.Str("type") == "LocationUnlock"))
            {
                var rawMap = reward.FirstTarget();
                var unlockedMap = ResolveMap(context, rawMap);
                var mapId = unlockedMap?.Id ?? rawMap;
                var mapName = unlockedMap?.Name ?? Name(context, rawMap);
                var related = context.Maps.FirstOrDefault(unlock => string.Equals(unlock.MapId, mapId, StringComparison.OrdinalIgnoreCase) && unlock.SourceKind == "StoryStep");
                context.Maps.Add(new(mapId, mapName, "SideTask", related?.ChapterId, id, Name(context, id)));
                if (related != null)
                    context.Impacts.Add(new(id, Name(context, id), "UnlocksStoryLocation", "Info", related.ChapterId!, Name(context, related.ChapterId!), related.SourceId, [], $"Unlocks {mapName}."));
            }
        }
    }

    private static void AddBatyaImpacts(BuildContext context, StoryChapterDto[] built)
    {
        // The trust checks in Batya point to intermediate steps absent in some builds.
        var batya = built.FirstOrDefault(candidate => candidate.ChapterId == StorylineIds.BatyaChapter);
        if (batya != null)
        {
            foreach (var conflict in context.Impacts.Where(impact => impact.ImpactKind == "FailsStoryStep" &&
                impact.SideTaskId is StorylineIds.MakeAmends or StorylineIds.MakeAmendsAlternate).ToArray())
            {
                var target = batya.Steps.FirstOrDefault(step => step.StepId == StorylineIds.BatyaReport);
                if (target != null)
                    context.Impacts.Add(conflict with
                    {
                        ChapterId = batya.ChapterId,
                        ChapterName = batya.Name,
                        AffectedStepId = target.StepId,
                        Summary = "Losing Lightkeeper's trust can close Batya before you collect the report."
                    });
            }
        }
    }

    private static StoryChapterDto[] LinkEvidence(StoryChapterDto[] built, StoryEvidenceCatalogDto catalog, StoryDecisionForkDto[] forks)
    {
        return built.Select(ch => ch with
        {
            MajorEvidenceIds = catalog.MajorItems.Where(item => item.ChapterId == ch.ChapterId).Select(item => item.VariableId).ToArray(),
            Steps = ch.Steps.Select(step =>
            {
                var losses = catalog.MajorItems.Concat(catalog.MinorItems)
                    .Where(item => item.SourceStepId == step.StepId && StoryEndingViabilityEvaluator.HasExclusiveSource(item))
                    .Select(item => item.VariableId).ToArray();
                return step with
                {
                    DecisionForkId = forks.FirstOrDefault(fork => fork.StepId == step.StepId)?.ForkId,
                    FailTriggers = step.FailTriggers.Select(trigger => losses.Length == 0 ? trigger : trigger with { Severity = "EvidenceLoss", AffectedEvidenceIds = losses }).ToArray()
                };
            }).ToArray()
        }).ToArray();
    }

    private StoryEndingDto BuildEnding(JsonElement ending)
    {
        var system = ending.Str("systemName");
        var title = ending.Str("id") switch
        {
            StorylineIds.Savior => "Savior",
            StorylineIds.Survivor => "Survivor",
            StorylineIds.Debtor => "Debtor",
            StorylineIds.Fallen => "Fallen",
            _ => system
        };
        return new StoryEndingDto(ending.Str("id"), system, title, locale.Text(system + " name"), ending.Rows("conditions").FirstOrDefault().FirstTarget(),
        ending.Rows("consequences").Select(consequence => locale.Text(consequence.Str("localizationKeyCaptionPVE"))).ToArray(), rewards?.ExtractRewardArray(ending.Field("rewards")) ?? []);
    }
    private static string? Empty(string value) => value.Length == 0 ? null : value;
}
