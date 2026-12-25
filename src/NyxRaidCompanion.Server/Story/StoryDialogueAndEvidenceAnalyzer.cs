using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryDialogueAndEvidenceAnalyzer(StoryLocalizationResolver locale)
{
    internal const string Major = StorylineIds.MajorEvidence;
    internal const string Minor = StorylineIds.MinorEvidence;

    internal (StoryEvidenceCatalogDto Catalog, StoryTapeDto[] Tapes, StoryDecisionForkDto[] Forks) Analyze(
        StoryData data, StoryChapterDto[] chapters, IReadOnlyList<StoryFieldAdvisoryDto> advisories)
    {
        var steps = chapters.SelectMany(chapter => chapter.Steps).ToArray();
        var lines = data.Dialogue.Rows("elements").SelectMany(dialog => dialog.Rows("Lines").Select(line => (Dialog: dialog, Line: line))).ToArray();
        var sources = steps.SelectMany(candidate => candidate.Objectives.Select(objective => (objective.TargetId, Step: candidate))).ToLookup(row => row.TargetId, row => row.Step);
        var catalog = BuildCatalog(data, chapters, steps, lines, sources);
        var chapterOrderById = chapters.ToDictionary(c => c.ChapterId, c => c.Order, StringComparer.OrdinalIgnoreCase);
        var tapes = data.Tapes
            .Select(tape => BuildTape(tape, chapters, catalog, sources, advisories))
            .OrderBy(tape => tape.ChapterId != null && chapterOrderById.TryGetValue(tape.ChapterId, out var ord) ? ord : int.MaxValue)
            .ThenBy(tape => tape, NaturalTapeComparer.Instance)
            .ToArray();
        return (catalog, tapes, BuildForks(lines, steps));
    }

    private StoryEvidenceCatalogDto BuildCatalog(StoryData data, StoryChapterDto[] chapters, StoryStepDto[] steps,
        (JsonElement Dialog, JsonElement Line)[] lines, ILookup<string?, StoryStepDto> sources)
    {
        var links = data.Notes.SelectMany(note => note.Field("links").Rows("items")).ToLookup(row => row.Str("templateId"));
        var evidence = new Dictionary<string, string>();
        var handIns = new Dictionary<string, string>();
        foreach (var (_, line) in lines)
        {
            var conditions = Conditions(line.Field("Trigger")).ToArray();
            var item = conditions.Select(condition => condition.Str("completableItemId")).FirstOrDefault(row => row.Length > 0);
            if (item == null) continue;
            var delivery = conditions.FirstOrDefault(condition => condition.Str("type") == "QuestStatus").Str("QuestId");
            if (delivery.Length > 0) handIns.TryAdd(item, delivery);
            foreach (var action in Setters(line)) evidence.TryAdd(action.Str("variableId"), item);
        }
        var tapeIds = data.Tapes.Select(tape => tape.Str("id")).ToHashSet();

        StoryEvidenceItemDto[] Group(string group, string tier)
        {
            var members = data.Groups.FirstOrDefault(row => row.Str("id") == group).Rows("variables").Select(row => row.ToString());
            return members.Select(variable =>
            {
                var tpl = evidence.GetValueOrDefault(variable, "");
                var source = sources[tpl].FirstOrDefault();
                source ??= steps.FirstOrDefault(step => links[tpl].Any(link =>
                    link.Rows("quests").Any(quest => quest.ToString() == step.StepId)));
                var mapping = data.Variables.Field(group).Field("quests");
                source ??= steps.FirstOrDefault(candidate => mapping.Str(candidate.StepId) == variable);
                // These loose finds have no direct condition. Link the visit to their spawn area.
                var visit = tpl switch
                {
                    StorylineIds.LabFolderTpl => StorylineIds.LabVisit, // The Lab
                    StorylineIds.GnezdoTapeTpl => StorylineIds.GnezdoVisit, // Gnezdo
                    StorylineIds.BoreasTapeTpl => StorylineIds.IcebreakerVisit, // Icebreaker
                    _ => null
                };
                source ??= steps.FirstOrDefault(candidate => candidate.StepId == (visit ?? handIns.GetValueOrDefault(tpl)));
                var warning = source?.FailTriggers.Count > 0 ? "Finish this step before its branch closes." : null;
                return new StoryEvidenceItemDto(variable, tpl, locale.Text(tpl + " Name", fallback: tpl), tier, tapeIds.Contains(tpl), source?.ChapterId,
                    chapters.FirstOrDefault(chapter => chapter.ChapterId == source?.ChapterId)?.Name, source?.StepId, warning);
            }).ToArray();
        }

        var required = steps.SelectMany(candidate => candidate.Objectives).FirstOrDefault(objective => objective.TargetId == Major)?.RequiredCount ?? 8;
        return new StoryEvidenceCatalogDto(Major, (int)required, Minor, Group(Major, "Major"), Group(Minor, "Minor"));
    }

    private StoryTapeDto BuildTape(JsonElement tape, StoryChapterDto[] chapters, StoryEvidenceCatalogDto catalog,
        ILookup<string?, StoryStepDto> sources, IReadOnlyList<StoryFieldAdvisoryDto> advisories)
    {
        var id = tape.Str("id");
        var name = locale.Text(id + " Name", fallback: id);
        var item = catalog.MajorItems.Concat(catalog.MinorItems).FirstOrDefault(row => row.ItemTpl == id);
        var step = sources[id].FirstOrDefault();
        var ids = sources[id].Select(candidate => candidate.StepId).Distinct().ToArray();
        if (ids.Length == 0 && item?.SourceStepId is string delivery) ids = [delivery];
        var chapterId = step?.ChapterId ?? item?.ChapterId;
        if (chapterId == null
            && (id is StorylineIds.RusPostTape001Tpl or StorylineIds.RusPostTape002Tpl
                || name.StartsWith("Rus Post", StringComparison.OrdinalIgnoreCase))
            && chapters.Any(chapter => chapter.ChapterId == StorylineIds.BlueFireChapter))
        {
            chapterId = StorylineIds.BlueFireChapter;
        }
        var chapterName = chapters.FirstOrDefault(chapter => chapter.ChapterId == chapterId)?.Name ?? item?.ChapterName;
        var hazard = advisories.FirstOrDefault(actionRow => actionRow.Category == "TapeOrder" && actionRow.StepIds.Intersect(ids).Any());
        var subs = tape.Rows("subtitles").Select(row => new StoryTapeSubtitleDto(row.Str("id"), row.Number("start"), row.Number("end"), locale.Text(row.Str("id")))).ToArray();
        return new StoryTapeDto(id, name, chapterId, chapterName,
            ids, item != null, item?.Tier, hazard?.Severity, hazard?.Message, subs);
    }

    private sealed class NaturalTapeComparer : IComparer<StoryTapeDto>
    {
        internal static readonly NaturalTapeComparer Instance = new();

        public int Compare(StoryTapeDto? x, StoryTapeDto? y)
        {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;
            var cmp = CompareNaturalText(x.Name, y.Name);
            return cmp != 0 ? cmp : string.Compare(x.TapeId, y.TapeId, StringComparison.OrdinalIgnoreCase);
        }

        private static int CompareNaturalText(string? a, string? b)
        {
            var sa = a ?? string.Empty;
            var sb = b ?? string.Empty;
            int ia = 0, ib = 0;
            while (ia < sa.Length && ib < sb.Length)
            {
                if (char.IsDigit(sa[ia]) && char.IsDigit(sb[ib]))
                {
                    int startA = ia, startB = ib;
                    while (ia < sa.Length && char.IsDigit(sa[ia])) ia++;
                    while (ib < sb.Length && char.IsDigit(sb[ib])) ib++;
                    var spanA = sa.AsSpan(startA, ia - startA).TrimStart('0');
                    var spanB = sb.AsSpan(startB, ib - startB).TrimStart('0');
                    if (spanA.Length != spanB.Length) return spanA.Length.CompareTo(spanB.Length);
                    var numCmp = spanA.CompareTo(spanB, StringComparison.Ordinal);
                    if (numCmp != 0) return numCmp;
                    var rawLenCmp = (ia - startA).CompareTo(ib - startB);
                    if (rawLenCmp != 0) return rawLenCmp;
                    continue;
                }

                var ca = char.ToUpperInvariant(sa[ia]);
                var cb = char.ToUpperInvariant(sb[ib]);
                if (ca != cb) return ca.CompareTo(cb);
                ia++;
                ib++;
            }

            return (sa.Length - ia).CompareTo(sb.Length - ib);
        }
    }

    private StoryDecisionForkDto[] BuildForks((JsonElement Dialog, JsonElement Line)[] lines, StoryStepDto[] steps)
    {
        var forks = new List<StoryDecisionForkDto>();
        foreach (var group in lines.Where(entry => entry.Line.Str("ConfirmationKey").Length > 0).GroupBy(entry =>
        {
            var key = entry.Line.Str("ConfirmationKey");
            return key[..Math.Max(0, key.LastIndexOf('_'))];
        }))
        {
            var options = group.GroupBy(entry => entry.Line.Str("ConfirmationKey")).Select(optionGroup =>
            {
                var (dialog, line) = optionGroup.OrderByDescending(entry => Setters(entry.Line).Count()).First();
                var action = Setters(line).FirstOrDefault();

                var key = optionGroup.Key;
                var label = locale.Text(key, dialog, key.Split('_')[^1]);
                var path = Routes(key);
                var outcome = path.Leads switch
                {
                    [StorylineIds.Debtor] => "Commits you to Debtor.",
                    [StorylineIds.Fallen] => "Commits you to Fallen.",
                    [StorylineIds.Survivor] => "Commits you to Survivor.",
                    [_] => "Continue toward Savior.",
                    _ => label
                };
                var setter = action.ValueKind != JsonValueKind.Undefined;
                return new StoryDecisionOptionDto(line.Str("Id"), label, label, setter ? action.Str("variableId") : null, setter ? (int)action.Number("value") : null, outcome, path.Leads, path.Locks);
            }).ToArray();
            var step = FindForkStep(group.Key, steps, options);
            if (step == null) continue;
            var trader = group.First().Dialog.Str("Trader");
            forks.Add(new(group.Key, step.ChapterId, step.StepId, trader, locale.Text(trader + " Nickname", fallback: step.TraderName), step.Title, true, options));
        }
        return forks.ToArray();
    }

    private static StoryStepDto? FindForkStep(string key, StoryStepDto[] steps, StoryDecisionOptionDto[] options)
    {
        if (key.EndsWith("_Sky_05", StringComparison.Ordinal))
        {
            return steps.FirstOrDefault(step => step.StepId == StorylineIds.GiveCaseToPrapor);
        }

        var variables = options.Select(option => option.VariableId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return steps.FirstOrDefault(step => step.Objectives.Any(objective => objective.TargetId != null && variables.Contains(objective.TargetId)))
            ?? steps.FirstOrDefault(step => step.StartRequirements.Any(requirement => requirement.TargetId != null && variables.Contains(requirement.TargetId)))
            ?? steps.LastOrDefault(step => step.FailTriggers.Any(trigger => trigger.TargetId != null && variables.Contains(trigger.TargetId)));
    }

    private static IEnumerable<JsonElement> Setters(JsonElement line) => line.Rows("Actions").Where(actionRow => actionRow.Str("saveScope") == "Profile" && actionRow.Str("type") == "SetVariable");
    private static IEnumerable<JsonElement> Conditions(JsonElement node) => node.Rows("Conditions").SelectMany(condition => Conditions(condition).Prepend(condition));

    private static (string[] Leads, string[] Locks) Routes(string key)
    {
        var savior = StorylineIds.Savior;
        var survivor = StorylineIds.Survivor;
        var fallen = StorylineIds.Fallen;
        var debtor = StorylineIds.Debtor;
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
