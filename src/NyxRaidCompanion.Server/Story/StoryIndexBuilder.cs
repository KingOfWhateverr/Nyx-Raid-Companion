using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryIndexBuilder(StoryLocalizationResolver locale, StoryDialogueAndEvidenceAnalyzer analyzer,
 StoryAdvisoriesCatalog advisories, TaskIndexRewardExtractor? rewards = null, MapLocaleResolver? mapLocale = null)
{
    internal StoryIndexResponseDto Build(StoryData data)
    {
        var tasks = data.Tasks;
        var impacts = new List<StorySideTaskImpactDto>();
        var traders = new List<StoryTraderUnlockDto>();
        var maps = new List<StoryLocationUnlockDto>();
        var tapeIds = data.Tapes.Select(x => x.Str("id")).ToHashSet();
        var groups = data.Groups.Select(x => x.Str("id")).ToHashSet();
        var chapters = data.Main.Rows("chapters").Select(c => c.Str("ChapterId")).Where(tasks.ContainsKey).ToArray();
        var story = chapters.SelectMany(id => tasks[id].Field("conditions").Rows("AvailableForFinish")).Select(x => x.Str("target")).Concat(chapters).ToHashSet();
        string Name(string id) => locale.Text(id + " name", tasks.GetValueOrDefault(id), locale.Text(id + " Name", fallback: id));
        string Trader(string id) => locale.Text(id + " Nickname", fallback: id);
        MapRefDto? ResolveMap(string? raw, MapSource source = MapSource.LocationId)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw.Trim();
            if (trimmed.Equals("any", StringComparison.OrdinalIgnoreCase)) return null;
            var canonical = MapIdentityRegistry.TryResolveCanonicalId(trimmed) ?? trimmed;
            var bucket = RaidBoardUiMetadataHelper.NormalizeMapBucketId(canonical) ?? canonical;
            var display = mapLocale?.GetDisplayName(bucket);
            if (string.IsNullOrWhiteSpace(display) || string.Equals(display, bucket, StringComparison.OrdinalIgnoreCase))
                display = EnglishFallbacks.TryGetMapName(bucket, out var english) ? english : Name(trimmed);
            return new MapRefDto(bucket, display, source);
        }
        MapRefDto? ResolveConditionMap(JsonElement condition)
        {
            if (condition.Str("conditionType") != "CounterCreator") return null;
            var resolved = new List<MapRefDto>();
            foreach (var sub in condition.Field("counter").Rows("conditions"))
            {
                if (sub.Str("conditionType") != "Location") continue;
                foreach (var target in sub.Targets())
                {
                    var mapped = ResolveMap(target.ToString(), MapSource.Target);
                    if (mapped != null && resolved.All(existing => !string.Equals(existing.Id, mapped.Id, StringComparison.OrdinalIgnoreCase)))
                        resolved.Add(mapped);
                }
            }
            return resolved.Count == 1 ? resolved[0] : null;
        }
        StoryChapterDto Chapter(string chapter, int order)
        {
            var root = tasks[chapter];
            var name = Name(chapter);
            StoryStepDto Step(JsonElement edge, int position)
            {
                var id = edge.Str("target");
                var task = tasks[id];
                var conditions = task.Field("conditions");
                var trader = task.Str("traderId");
                var location = task.Str("location");
                var map = ResolveMap(location);
                var notes = new List<StoryNoteDto>();
                void Note(string key, string stage, string? condition = null)
                {
                    if (key.Length != 0) notes.Add(new(key, stage, condition, locale.Text(key + " questNoteText", task)));
                }
                foreach (var stage in new[] { "Started", "Success", "Fail" }) Note(task.Field("notes").Str(stage), stage);
                bool Side(JsonElement c) => c.Str("conditionType") == "Quest" && tasks.TryGetValue(c.Str("target"), out var other) && !story.Contains(c.Str("target")) && !other.Flag("notDisplayedQuest");
                StoryObjectiveDto Objective(JsonElement c)
                {
                    var cid = c.Str("id");
                    var type = c.Str("conditionType");
                    var targets = c.Targets().Select(t => t.ToString()).Where(t => t.Length != 0).ToArray();
                    var target = targets.FirstOrDefault();
                    var count = c.Number("value", 1);
                    var note = c.Str("questNoteId");
                    Note(note, "Condition", cid);
                    var items = type is "HandoverItem" or "FindItem" or "LeaveItemAtLocation" or "PlaceBeacon" or "CompletableItem";
                    var label = target == null ? null : type == "TraderStanding" ? Trader(target) : Name(target);
                    var text = locale.Text(cid, task, label ?? (type == "Quest" ? "Complete the linked task" : type));
                    var objMap = ResolveConditionMap(c) ?? map;
                    if (Side(c)) impacts.Add(new(target!, label!, "RequiredForStory", "Info", chapter, name, id, [], $"{label} affects access to {name}."));
                    return new(cid, type, text, locale.Text(cid + "_hint", task), target, label, count, type == "CompletableItem", target != null && tapeIds.Contains(target),
                    target != null && groups.Contains(target) ? target : null, Empty(note), Empty(c.Str("parentId")), objMap,
                    items && targets.Length > 0 ? [new(targets, targets.Select(Name).ToArray(), (int)count, c.Flag("onlyFoundInRaid"), targets.Length == 1 ? "Exact" : "AnyOf")] : []);
                }
                StoryFailTriggerDto Fail(JsonElement c)
                {
                    var target = c.Str("target");
                    var label = Name(target);
                    if (label == target && target.Length != 0) label = "the linked step";
                    var failed = c.Rows("status").Any(s => s.ToString() is "5" or "Fail" or "Failed");
                    var side = Side(c);
                    var trust = target is "6391d90f4ed9512be67647df" or "6391d912f8e5dd32bf4e3ab2";
                    var savior = target is StoryEndingViabilityEvaluator.SkierTask or "68e9156369a053d132045c56";
                    string[] affected = savior ? [StoryEndingViabilityEvaluator.Savior] : [];
                    var kind = c.Str("conditionType") switch
                    {
                        "Quest" when trust => "LightkeeperTrust",
                        "Quest" when side => "SideTaskConflict",
                        "Quest" => failed ? "QuestFailed" : "QuestCompleted",
                        "GlobalVariableValue" => "VariableChoice",
                        "CounterCreator" => c.Field("counter").Rows("conditions").Any(x => x.Str("conditionType") == "Kills") ? "KillForbiddenTarget" : "RaidExitFail",
                        _ => "Other"
                    };
                    var severity = savior ? "EndingLockout" : kind == "RaidExitFail" ? id == "67bc9d70adb794ecb40f5755" ? "Penalty" : "ResetAttempt" : "BranchCancel";
                    var summary = kind switch
                    {
                        "KillForbiddenTarget" => "Killing a Scav fails this step.",
                        "RaidExitFail" => severity == "Penalty" ? "Two unsuccessful runs trigger a penalty." : "An unsuccessful raid resets this attempt.",
                        "VariableChoice" => "Choosing the alternate option closes this branch.",
                        "Other" => "This condition can close the branch.",
                        _ => $"{(failed ? "Failing" : "Completing")} {label} closes this step in {name}."
                    };
                    if (side) impacts.Add(new(target, label, "FailsStoryStep", savior || trust ? "Critical" : "Warning", chapter, name, id, affected, summary));
                    return new(c.Str("id"), kind, severity, id, Empty(target), Empty(label), summary, affected, []);
                }
                var objectives = conditions.Rows("AvailableForFinish").Select(Objective).ToArray();
                if (map == null)
                {
                    var inferredMaps = objectives.Select(o => o.Map).OfType<MapRefDto>().DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (inferredMaps.Length == 1) map = inferredMaps[0];
                }
                var title = locale.Text(id + " name", task, objectives.FirstOrDefault(o => o.Text != o.TargetId)?.Text ?? name);
                foreach (var r in task.Field("rewards").Rows("Success"))
                {
                    var target = r.Str("target");
                    if (r.Str("type") == "TraderUnlock") traders.Add(new(target, Trader(target), chapter, name, id, title));
                    if (r.Str("type") == "LocationUnlock")
                    {
                        var unlockedMap = ResolveMap(target);
                        maps.Add(new(unlockedMap?.Id ?? target, unlockedMap?.Name ?? Name(target), "StoryStep", chapter, id, title));
                    }
                }
                var finisher = edge.Flag("isFinisher");
                var optional = !finisher && (id is "6915bb52dff93d50490eaf54" or "68f9ef8a1dbc7a9f81001a87"
                    || edge.Flag("isOptional") || objectives.Any(o => o.Text.Contains("(Optional)", StringComparison.OrdinalIgnoreCase)));
                var requirements = conditions.Rows("AvailableForStart").Select(c =>
                {
                    var o = Objective(c);
                    var type = o.ConditionType;
                    return new TaskStartRequirementDto(type, Empty(c.Str("compareMethod")), c.Number("value"), type == "Quest" ? o.TargetId : null,
                        type.StartsWith("Trader", StringComparison.Ordinal) ? o.TargetId : null,
                        c.Rows("status").Where(v => v.ValueKind == JsonValueKind.Number).Select(v => v.GetInt32()).ToArray(),
                        TargetId: o.TargetId, Label: o.TargetName);
                }).ToArray();
                return new(id, position, chapter, trader, Trader(trader), map, finisher,
                    task.Flag("notDisplayedQuest") || task.Flag("secretQuest"), optional, title, objectives, requirements,
                    conditions.Rows("Fail").Select(Fail).ToArray(), notes, null, advisories.Entries.Where(a => a.StepIds.Contains(id)).Select(a => a.AdvisoryId).ToArray());
            }
            var steps = root.Field("conditions").Rows("AvailableForFinish").Where(e => tasks.GetValueOrDefault(e.Str("target")).Field("conditions").ValueKind == JsonValueKind.Object).DistinctBy(e => e.Str("target")).Select(Step).ToArray();
            return new(chapter, order, name, locale.Text(chapter + " description", root), data.Notes.Count(n => n.Str("chapterId") == chapter), steps.Sum(s => s.FailTriggers.Count), [], steps);
        }
        var built = chapters.Select(Chapter).ToArray();
        var (catalog, tapes, forks) = analyzer.Analyze(data, built, advisories.Entries);
        foreach (var (id, task) in tasks.Where(x => !story.Contains(x.Key)))
        {
            foreach (var reward in task.Field("rewards").Rows("Success").Where(r => r.Str("type") == "LocationUnlock"))
            {
                var rawMap = reward.Str("target");
                var unlockedMap = ResolveMap(rawMap);
                var mapId = unlockedMap?.Id ?? rawMap;
                var mapName = unlockedMap?.Name ?? Name(rawMap);
                var related = maps.FirstOrDefault(m => string.Equals(m.MapId, mapId, StringComparison.OrdinalIgnoreCase) && m.SourceKind == "StoryStep");
                maps.Add(new(mapId, mapName, "SideTask", related?.ChapterId, id, Name(id)));
                if (related != null) impacts.Add(new(id, Name(id), "UnlocksStoryLocation", "Info", related.ChapterId!, Name(related.ChapterId!), related.SourceId, [], $"Unlocks {mapName}."));
            }
        }
        // The trust checks in Batya point to intermediate steps absent in some builds.
        var batya = built.FirstOrDefault(c => c.ChapterId == "68da36cf7cff54fc6109874a");
        if (batya != null)
        {
            foreach (var conflict in impacts.Where(i => i.ImpactKind == "FailsStoryStep" &&
                i.SideTaskId is "6391d90f4ed9512be67647df" or "6391d912f8e5dd32bf4e3ab2").ToArray())
            {
                var target = batya.Steps.FirstOrDefault(s => s.StepId == "68caba4119f13a8d1b0ad3ac");
                if (target != null) impacts.Add(conflict with
                {
                    ChapterId = batya.ChapterId,
                    ChapterName = batya.Name,
                    AffectedStepId = target.StepId,
                    Summary = "Losing Lightkeeper's trust can close Batya before you collect the report."
                });
            }
        }
        var linked = built.Select(ch => ch with
        {
            MajorEvidenceIds = catalog.MajorItems.Where(i => i.ChapterId == ch.ChapterId).Select(i => i.VariableId).ToArray(),
            Steps = ch.Steps.Select(s =>
            {
                var losses = catalog.MajorItems.Concat(catalog.MinorItems).Where(i => i.SourceStepId == s.StepId && StoryEndingViabilityEvaluator.HasExclusiveSource(i)).Select(i => i.VariableId).ToArray();
                return s with
                {
                    DecisionForkId = forks.FirstOrDefault(f => f.StepId == s.StepId)?.ForkId,
                    FailTriggers = s.FailTriggers.Select(f => losses.Length == 0 ? f : f with { Severity = "EvidenceLoss", AffectedEvidenceIds = losses }).ToArray()
                };
            }).ToArray()
        }).ToArray();
        var endings = data.Endings.Rows("elements").Select(e =>
        {
            var system = e.Str("systemName");
            var title = e.Str("id") switch { StoryEndingViabilityEvaluator.Savior => "Savior", StoryEndingViabilityEvaluator.Survivor => "Survivor", StoryEndingViabilityEvaluator.Debtor => "Debtor", StoryEndingViabilityEvaluator.Fallen => "Fallen", _ => system };
            return new StoryEndingDto(e.Str("id"), system, title, locale.Text(system + " name"), e.Rows("conditions").FirstOrDefault().Str("target"),
            e.Rows("consequences").Select(x => locale.Text(x.Str("localizationKeyCaptionPVE"))).ToArray(), rewards?.ExtractRewardArray(e.Field("rewards")) ?? []);
        }).ToArray();
        var dto = new StoryIndexResponseDto(RaidBoardVersions.ApiVersion, "", locale.Locale, default, linked, endings, catalog, tapes, forks, impacts, traders, maps, advisories.Entries);
        return dto with { StoryIndexVersion = StoryIndexProvider.Version(dto), GeneratedAtUtc = DateTimeOffset.UtcNow };
    }
    private static string? Empty(string value) => value.Length == 0 ? null : value;
}
