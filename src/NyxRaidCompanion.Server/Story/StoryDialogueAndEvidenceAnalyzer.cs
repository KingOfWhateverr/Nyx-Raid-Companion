using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryDialogueAndEvidenceAnalyzer(StoryLocalizationResolver locale)
{
    internal const string Major = "68e7f5b31005ee5e080a9809";
    internal const string Minor = "68f0179b10c4d133d6e4b439";

    internal (StoryEvidenceCatalogDto Catalog, StoryTapeDto[] Tapes, StoryDecisionForkDto[] Forks) Analyze(
    StoryData data, StoryChapterDto[] chapters, IReadOnlyList<StoryFieldAdvisoryDto> advisories)
    {
        var steps = chapters.SelectMany(c => c.Steps).ToArray();
        var lines = data.Dialogue.Rows("elements").SelectMany(d => d.Rows("Lines").Select(line => (Dialog: d, Line: line))).ToArray();
        var sources = steps.SelectMany(s => s.Objectives.Select(o => (o.TargetId, Step: s))).ToLookup(x => x.TargetId, x => x.Step);
        var links = data.Notes.SelectMany(n => n.Field("links").Rows("items")).ToLookup(x => x.Str("templateId"));
        var evidence = new Dictionary<string, string>();
        var handIns = new Dictionary<string, string>();
        foreach (var (_, line) in lines)
        {
            var conditions = Conditions(line.Field("Trigger")).ToArray();
            var item = conditions.Select(c => c.Str("completableItemId")).FirstOrDefault(x => x.Length > 0);
            if (item == null) continue;
            var delivery = conditions.FirstOrDefault(c => c.Str("type") == "QuestStatus").Str("QuestId");
            if (delivery.Length > 0) handIns.TryAdd(item, delivery);
            foreach (var action in Setters(line)) evidence.TryAdd(action.Str("variableId"), item);
        }
        var tapeIds = data.Tapes.Select(t => t.Str("id")).ToHashSet();
        StoryChapterDto? Chapter(StoryStepDto? step) => chapters.FirstOrDefault(c => c.ChapterId == step?.ChapterId);
        StoryEvidenceItemDto[] Group(string group, string tier)
        {
            var members = data.Groups.FirstOrDefault(x => x.Str("id") == group).Rows("variables").Select(x => x.ToString());
            return members.Select(variable =>
            {
                var tpl = evidence.GetValueOrDefault(variable, "");
                var source = sources[tpl].FirstOrDefault() ?? steps.FirstOrDefault(s => links[tpl].Any(x => x.Rows("quests").Any(y => y.ToString() == s.StepId)));
                var mapping = data.Variables.Field(group).Field("quests");
                source ??= steps.FirstOrDefault(s => mapping.Str(s.StepId) == variable);
                // These loose finds have no direct condition. Link the visit to their spawn area.
                var visit = tpl switch
                {
                    "689b5072665c386d9c007a41" => "67ced0157844ea90d80fd6a5", // The Lab
                    "6888958794cca0a80b070ae9" => "6915bb41efc107ce960110d9", // Gnezdo
                    "69bb4673d6c67f6265004aca" => "69c14feae2c5125aa504e9d7", // Icebreaker
                    _ => null
                };
                var warning = source?.FailTriggers.Count > 0 ? "Finish this step before its branch closes." : null;
                source ??= steps.FirstOrDefault(s => s.StepId == (visit ?? handIns.GetValueOrDefault(tpl)));
                return new StoryEvidenceItemDto(variable, tpl, locale.Text(tpl + " Name", fallback: tpl), tier, tapeIds.Contains(tpl), source?.ChapterId, Chapter(source)?.Name, source?.StepId, warning);
            }).ToArray();
        }
        var required = steps.SelectMany(s => s.Objectives).FirstOrDefault(o => o.TargetId == Major)?.RequiredCount ?? 8;
        var catalog = new StoryEvidenceCatalogDto(Major, (int)required, Minor, Group(Major, "Major"), Group(Minor, "Minor"));
        var tapes = data.Tapes.Select(t =>
        {
            var id = t.Str("id");
            var item = catalog.MajorItems.Concat(catalog.MinorItems).FirstOrDefault(x => x.ItemTpl == id);
            var step = sources[id].FirstOrDefault();
            var ids = sources[id].Select(s => s.StepId).Distinct().ToArray();
            if (ids.Length == 0 && item?.SourceStepId is string delivery) ids = [delivery];
            var hazard = advisories.FirstOrDefault(a => a.Category == "TapeOrder" && a.StepIds.Intersect(ids).Any());
            var subs = t.Rows("subtitles").Select(x => new StoryTapeSubtitleDto(x.Str("id"), x.Number("start"), x.Number("end"), locale.Text(x.Str("id")))).ToArray();
            return new StoryTapeDto(id, locale.Text(id + " Name", fallback: id), step?.ChapterId ?? item?.ChapterId, Chapter(step)?.Name ?? item?.ChapterName, ids, item != null, item?.Tier, hazard?.Severity, hazard?.Message, subs);
        }).ToArray();
        var forks = new List<StoryDecisionForkDto>();
        foreach (var group in lines.Where(x => x.Line.Str("ConfirmationKey").Length > 0).GroupBy(x =>
        {
            var key = x.Line.Str("ConfirmationKey");
            return key[..Math.Max(0, key.LastIndexOf('_'))];
        }))
        {
            var options = group.GroupBy(x => x.Line.Str("ConfirmationKey")).Select(g =>
            {
                var (dialog, line) = g.OrderByDescending(x => Setters(x.Line).Count()).First();
                var action = Setters(line).FirstOrDefault();

                var key = g.Key;
                var label = locale.Text(key, dialog, key.Split('_')[^1]);
                var path = Routes(key);
                var outcome = path.Leads.Length == 1 ? path.Leads[0] switch
                {
                    StoryEndingViabilityEvaluator.Debtor => "Commits you to Debtor.",
                    StoryEndingViabilityEvaluator.Fallen => "Commits you to Fallen.",
                    StoryEndingViabilityEvaluator.Survivor => "Commits you to Survivor.",
                    _ => "Continue toward Savior."
                } : label;
                var setter = action.ValueKind != JsonValueKind.Undefined;
                return new StoryDecisionOptionDto(line.Str("Id"), label, label, setter ? action.Str("variableId") : null, setter ? (int)action.Number("value") : null, outcome, path.Leads, path.Locks);
            }).ToArray();
            var step = group.Key.EndsWith("_Sky_05", StringComparison.Ordinal) ? steps.FirstOrDefault(s => s.StepId == "679cdee4ce3a208fee0ad657") :
            steps.FirstOrDefault(s => s.Objectives.Any(o => options.Any(x => x.VariableId != null && x.VariableId == o.TargetId))) ??
            steps.FirstOrDefault(s => s.StartRequirements.Any(o => options.Any(x => x.VariableId != null && x.VariableId == o.TargetId))) ??
            steps.LastOrDefault(s => s.FailTriggers.Any(o => options.Any(x => x.VariableId != null && x.VariableId == o.TargetId)));
            if (step == null) continue;
            var trader = group.First().Dialog.Str("Trader");
            forks.Add(new(group.Key, step.ChapterId, step.StepId, trader, locale.Text(trader + " Nickname", fallback: step.TraderName), step.Title, true, options));
        }
        return (catalog, tapes, forks.ToArray());
    }

    private static IEnumerable<JsonElement> Setters(JsonElement line) => line.Rows("Actions").Where(a => a.Str("saveScope") == "Profile" && a.Str("type") == "SetVariable");
    private static IEnumerable<JsonElement> Conditions(JsonElement node) => node.Rows("Conditions").SelectMany(c => Conditions(c).Prepend(c));

    private static (string[] Leads, string[] Locks) Routes(string key)
    {
        var savior = StoryEndingViabilityEvaluator.Savior;
        var survivor = StoryEndingViabilityEvaluator.Survivor;
        var fallen = StoryEndingViabilityEvaluator.Fallen;
        var debtor = StoryEndingViabilityEvaluator.Debtor;
        return key switch
        {
            "PopUpWarningconsequences_Open_case_03_refuse" => ([survivor], [savior, fallen, debtor]),
            "PopUpWarningconsequences_Open_case_03_accept" => ([savior, fallen, debtor], [survivor]),
            "PopUpWarningconsequences_For_hum_01_refuse" => ([fallen], [savior, survivor, debtor]),
            "PopUpWarningconsequences_For_hum_01_accept" => ([savior, debtor], [fallen]),
            "PopUpWarningconsequences_For_hum_01_continue_refuse" => ([debtor], [savior, survivor, fallen]),
            "PopUpWarningconsequences_For_hum_01_continue_accept" => ([savior], [debtor]),
            _ => ([], [])
        };
    }
}
