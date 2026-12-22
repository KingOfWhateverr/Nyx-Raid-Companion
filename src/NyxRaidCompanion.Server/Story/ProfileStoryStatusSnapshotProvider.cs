using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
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
        var pmc = selected.PmcData as PmcData;
        var tasks = (pmc?.Quests ?? []).GroupBy(t => t.QId.ToString()).ToDictionary(g => g.Key, g => g.Last());
        var status = tasks.ToDictionary(x => x.Key, x => (int)x.Value.Status);
        var variables = (pmc?.Variables ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value);
        var inventory = selected.GetInventory();
        var owned = inventory.Items.Where(i => inventory.GetGeneralLocation(i) != InventoryLocation.Excluded).Select(i => i.TemplateId).ToHashSet();
        var steps = index.Chapters.SelectMany(c => c.Steps).DistinctBy(s => s.StepId).ToArray();
        var complete = (pmc?.CompletableItems ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value ? "Completed" : "InInventory");
        foreach (var id in steps.SelectMany(s => s.Objectives).Where(o => o.IsCompletableItem).Select(o => o.TargetId)
        .Concat(index.Tapes.Select(t => t.TapeId)).Concat(index.EvidenceCatalog.MajorItems.Concat(index.EvidenceCatalog.MinorItems).Select(i => i.ItemTpl)))
            if (!string.IsNullOrEmpty(id)) complete.TryAdd(id, owned.Contains(id) ? "InInventory" : "Missing");
        double Standing(string id) => pmc?.TradersInfo?.FirstOrDefault(x => x.Key.ToString() == id).Value?.Standing ?? 0;
        var level = pmc?.Hideout?.Areas?.FirstOrDefault(a => (int)a.Type == 11)?.Level ?? 0;
        var profile = new StoryProfileSnapshot(status, status, variables, complete, (pmc?.Ending?.Achieved ?? []).ToHashSet(), owned, level,
        Standing("579dc571d53a0658a154fbec"), Standing("656f0f98d80a697f855d34b1"));
        var evaluation = StoryEndingViabilityEvaluator.Evaluate(index, profile);
        var counters = (pmc?.TaskConditionCounters ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value?.Value ?? 0);
        var live = steps.ToDictionary(s => s.StepId, s =>
        {
            var done = tasks.GetValueOrDefault(s.StepId)?.CompletedConditions ?? [];
            var progress = s.Objectives.DistinctBy(o => o.ConditionId).ToDictionary(o => o.ConditionId, o =>
            {
                var current = done.Contains(o.ConditionId) ? o.RequiredCount : o.ConditionType switch
                {
                    "GlobalVariableValue" when o.VariableGroupId == index.EvidenceCatalog.MajorGroupId => evaluation.MajorEvidenceDelivered,
                    "GlobalVariableValue" when o.VariableGroupId == index.EvidenceCatalog.MinorGroupId => evaluation.MinorEvidenceDelivered,
                    "GlobalVariableValue" when o.TargetId != null => variables.GetValueOrDefault(o.TargetId),
                    "TraderStanding" when o.TargetId != null => Standing(o.TargetId),
                    "CompletableItem" when o.TargetId != null && complete.GetValueOrDefault(o.TargetId) == "Completed" => 1,
                    _ => counters.GetValueOrDefault(o.ConditionId)
                };
                return new StoryConditionProgressDto(current, o.RequiredCount);
            });
            return new StoryStepLiveStatusDto(s.StepId, status.GetValueOrDefault(s.StepId), done.ToArray(), progress);
        });
        var chapters = index.Chapters.Select(c => new StoryChapterLiveStatusDto(c.ChapterId, status.GetValueOrDefault(c.ChapterId),
        c.Steps.Count(s => live[s.StepId].Status == 4), c.Steps.Count(s => live[s.StepId].Status is 2 or 3),
        c.Steps.Count(s => live[s.StepId].Status == 5), c.Steps.Count)).ToArray();
        var unlockedLocations = (pmc?.UnlockedLocations ?? [])
            .Select(loc => MapIdentityRegistry.TryResolveCanonicalId(loc) ?? loc)
            .Where(loc => !string.IsNullOrWhiteSpace(loc))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var result = new StoryStatusResponseDto(index.ApiVersion, index.StoryIndexVersion, "", selected.ProfileId, false, chapters, live, variables, complete,
        (pmc?.QuestNotes ?? []).Where(x => x.Value).Select(x => x.Key.ToString()).ToArray(), unlockedLocations,
        evaluation.EndingStates, evaluation.EvidenceStates, evaluation.TapeStates, evaluation.ActiveHazards, evaluation.MajorEvidenceDelivered,
        evaluation.MajorEvidenceLost, index.EvidenceCatalog.MajorRequiredCount, evaluation.MinorEvidenceDelivered, evaluation.ArmoredCaseChoice,
        level, profile.FenceStanding, profile.BtrStanding);
        return result with { StoryStatusVersion = StoryIndexProvider.Version(result) };
    }
}
