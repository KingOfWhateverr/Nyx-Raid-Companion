using System.Globalization;
using System.Text;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Scoped)]
public sealed class ProfileStoryStatusSnapshotProvider(StoryIndexProvider provider, RaidBoardSnapshotCache cache)
{
    internal StoryStatusResponseDto Get(SelectedPmcProfileResult selected)
    {
        var index = provider.Get();
        return cache.GetOrCreate("story", selected.ProfileId, TimeSpan.FromSeconds(2), () => Build(index, selected), x => x.StoryIndexVersion == index.StoryIndexVersion);
    }
    internal static object Response(StoryStatusResponseDto dto, string? known) =>
    string.Equals(dto.StoryStatusVersion, known, StringComparison.OrdinalIgnoreCase) ?
    new StoryStatusUnchangedResponseDto(dto.ApiVersion, dto.StoryIndexVersion, dto.StoryStatusVersion, dto.ProfileId, true) : dto;

    internal static StoryStatusResponseDto Build(StoryIndexResponseDto index, SelectedPmcProfileResult selected)
    {
        var ids = StringComparer.OrdinalIgnoreCase;
        var pmc = selected.PmcData as PmcData;
        var tasks = (pmc?.Quests ?? []).GroupBy(t => t.QId.ToString(), ids).ToDictionary(g => g.Key, g => g.Last(), ids);
        var status = tasks.ToDictionary(x => x.Key, x => (int)x.Value.Status, ids);
        var variables = (pmc?.Variables ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value, ids);
        var inventory = selected.GetInventory();
        var owned = inventory.Items.Where(i => inventory.GetGeneralLocation(i) != InventoryLocation.Excluded).Select(i => i.TemplateId).ToHashSet(ids);
        var steps = index.Chapters.SelectMany(c => c.Steps).DistinctBy(s => s.StepId, ids).ToArray();
        var complete = (pmc?.CompletableItems ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value ? "Completed" : "InInventory", ids);
        foreach (var id in steps.SelectMany(s => s.Objectives).Where(o => o.IsCompletableItem).Select(o => o.TargetId)
        .Concat(index.Tapes.Select(t => t.TapeId)).Concat(index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems).Select(i => i.ItemTpl)))
            if (!string.IsNullOrEmpty(id)) complete.TryAdd(id, owned.Contains(id) ? "InInventory" : "Missing");
        double Standing(string id) => pmc?.TradersInfo?.FirstOrDefault(x => ids.Equals(x.Key.ToString(), id)).Value?.Standing ?? 0;
        var level = pmc?.Hideout?.Areas?.FirstOrDefault(a => (int)a.Type == 11)?.Level ?? 0;
        var profile = new StoryProfileSnapshot(status, status, variables, complete, (pmc?.Ending?.Achieved ?? []).ToHashSet(ids), owned, level,
        Standing("579dc571d53a0658a154fbec"), Standing("656f0f98d80a697f855d34b1"));
        var evaluation = StoryEndingViabilityEvaluator.Evaluate(index, profile);
        var counters = (pmc?.TaskConditionCounters ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value?.Value ?? 0, ids);
        var live = steps.ToDictionary(s => s.StepId, s =>
        {
            var done = (tasks.GetValueOrDefault(s.StepId)?.CompletedConditions ?? []).ToHashSet(ids);
            var progress = s.Objectives.DistinctBy(o => o.ConditionId, ids).ToDictionary(o => o.ConditionId, o =>
            {
                var current = done.Contains(o.ConditionId) ? o.RequiredCount : o.ConditionType switch
                {
                    "GlobalVariableValue" when ids.Equals(o.VariableGroupId, index.EvidenceCatalog.MajorGroupId) => evaluation.MajorEvidenceDelivered,
                    "GlobalVariableValue" when ids.Equals(o.VariableGroupId, index.EvidenceCatalog.MinorGroupId) => evaluation.MinorEvidenceDelivered,
                    "GlobalVariableValue" when o.TargetId != null => variables.GetValueOrDefault(o.TargetId),
                    "TraderStanding" when o.TargetId != null => Standing(o.TargetId),
                    "CompletableItem" when o.TargetId != null && complete.GetValueOrDefault(o.TargetId) == "Completed" => 1,
                    _ => counters.GetValueOrDefault(o.ConditionId)
                };
                return new StoryConditionProgressDto(current, o.RequiredCount);
            }, ids);
            return new StoryStepLiveStatusDto(s.StepId, status.GetValueOrDefault(s.StepId), done.Order(ids).ToArray(), progress);
        }, ids);
        var chapters = index.Chapters.Select(c => new StoryChapterLiveStatusDto(c.ChapterId, status.GetValueOrDefault(c.ChapterId),
        c.Steps.Count(s => live[s.StepId].Status == 4), c.Steps.Count(s => live[s.StepId].Status is 2 or 3),
        c.Steps.Count(s => live[s.StepId].Status == 5), c.Steps.Count)).ToArray();
        var unlockedLocations = (pmc?.UnlockedLocations ?? [])
            .Select(loc => RaidBoardUiMetadataHelper.NormalizeMapBucketId(MapIdentityRegistry.TryResolveCanonicalId(loc) ?? loc))
            .OfType<string>().Distinct(ids).Order(ids)
            .ToArray();
        var result = new StoryStatusResponseDto(index.ApiVersion, index.StoryIndexVersion, "", selected.ProfileId, false, chapters, live, variables, complete,
        (pmc?.QuestNotes ?? []).Where(x => x.Value).Select(x => x.Key.ToString()).Distinct(ids).Order(ids).ToArray(), unlockedLocations,
        evaluation.EndingStates, evaluation.EvidenceStates, evaluation.TapeStates, evaluation.ActiveHazards, evaluation.MajorEvidenceDelivered,
        evaluation.MajorEvidenceLost, index.EvidenceCatalog.MajorRequiredCount, evaluation.MinorEvidenceDelivered, evaluation.ArmoredCaseChoice,
        level, profile.FenceStanding, profile.BtrStanding);
        return result with { StoryStatusVersion = Version(result) };
    }

    private static string Version(StoryStatusResponseDto status)
    {
        var buffer = new StringBuilder();
        var ids = StringComparer.OrdinalIgnoreCase;
        void Add(string? value) => buffer.Append(value?.Length ?? -1).Append(':').Append(value);
        void Number(double value) => Add(value.ToString("R", CultureInfo.InvariantCulture));

        Add(status.StoryIndexVersion);
        Add(status.ProfileId);
        // The index fixes chapter order, objective targets and advisory text.
        foreach (var chapter in status.Chapters) Number(chapter.Status);
        foreach (var step in status.StepStatuses.Values.OrderBy(s => s.StepId, ids))
        {
            Add(step.StepId);
            Number(step.Status);
            foreach (var id in step.CompletedConditionIds) Add(id);
            buffer.Append('|');
            foreach (var (id, progress) in step.ConditionProgress.OrderBy(p => p.Key, ids))
            {
                Add(id);
                Number(progress.Current);
            }
            buffer.Append('|');
        }
        buffer.Append('|');
        foreach (var (id, value) in status.Variables.OrderBy(p => p.Key, ids)) { Add(id); Number(value); }
        foreach (var states in new[] { status.CompletableItems, status.EvidenceStates, status.TapeStates })
        {
            buffer.Append('|');
            foreach (var (id, state) in states.OrderBy(p => p.Key, ids)) { Add(id); Add(state); }
        }
        buffer.Append('|');
        foreach (var id in status.UnlockedNoteIds) Add(id);
        buffer.Append('|');
        foreach (var id in status.UnlockedLocations) Add(id);
        buffer.Append('|');
        foreach (var ending in status.EndingStates)
        {
            Add(ending.State);
            foreach (var reason in ending.Reasons) Add(reason);
            buffer.Append('|');
        }
        foreach (var hazard in status.ActiveHazards) { Add(hazard.HazardId); Add(hazard.StepId); Add(hazard.RelatedSideTaskId); }
        Add(status.ArmoredCaseChoice);
        Number(status.IntelCenterLevel);
        Number(status.FenceStanding);
        Number(status.BtrStanding);
        return Sha256Hex.Compute(buffer.ToString());
    }
}
