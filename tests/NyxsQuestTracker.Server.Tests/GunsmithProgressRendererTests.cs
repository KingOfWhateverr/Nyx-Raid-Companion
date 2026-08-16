using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class GunsmithProgressRendererTests
{
    [Fact]
    public void BuildQuestListOrdersNumberedPartsBeforeAlphabeticalSpecialOrders()
    {
        var snapshot = CreateSnapshot(
            CreateQuest("part-10", "Gunsmith - Part 10"),
            CreateQuest("special-z", "Gunsmith - Special Order"),
            CreateQuest("other", "The Tarkov Shooter - Part 1"),
            CreateQuest("part-2", "Gunsmith - Part 2"),
            CreateQuest("special-a", "Gunsmith - Old Friends Request"));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(snapshot, static _ => null);

        Assert.Equal(
            ["part-2", "part-10", "special-a", "special-z"],
            quests.Select(static quest => quest.Quest.QuestId));
        Assert.Equal([2, 10, null, null], quests.Select(static quest => quest.PartNumber));
    }

    [Fact]
    public void BuildQuestListUsesLocalizedTitleAndFlattensLeafObjectives()
    {
        var leaf = CreateObjective("leaf-objective", "leaf-condition", "Install the requested parts");
        var root = CreateObjective("root-objective", "root-condition", null, [leaf]);
        var snapshot = CreateSnapshot(CreateQuest("localized", "Internal quest name", [root]));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(
            snapshot,
            key => key == "localized name" ? "Gunsmith - Part 3" : null);

        var quest = Assert.Single(quests);
        Assert.Equal(3, quest.PartNumber);
        var objective = Assert.Single(quest.Objectives);
        Assert.Equal("leaf-objective", objective.ObjectiveId);
        Assert.Equal("Install the requested parts", objective.ConditionText);
    }

    [Fact]
    public void BuildQuestListOrdersByIndexProvidedEffectiveUnlockLevelBeforePartNumber()
    {
        var snapshot = CreateSnapshot(
            CreateQuest("part-2", "Gunsmith - Part 2", minLevel: 12),
            CreateQuest("special", "Gunsmith - Early Special Order", minLevel: 5),
            CreateQuest("part-1", "Gunsmith - Part 1", minLevel: 10));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(snapshot, static _ => null);

        Assert.Equal(["special", "part-1", "part-2"], quests.Select(static quest => quest.Quest.QuestId));
    }

    [Fact]
    public void BuildQuestListPlacesPrerequisitesBeforeDependents()
    {
        var snapshot = CreateSnapshot(
            CreateQuest("part-2", "Gunsmith - Part 2", minLevel: 1, prerequisiteQuestIds: ["part-10"]),
            CreateQuest("part-1", "Gunsmith - Part 1", minLevel: 10),
            CreateQuest("part-10", "Gunsmith - Part 10", minLevel: 10));

        var quests = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(snapshot, static _ => null);

        Assert.Equal(["part-1", "part-10", "part-2"], quests.Select(static quest => quest.Quest.QuestId));
    }

    [Fact]
    public void BuildQuestListUsesDeterministicFallbackForPrerequisiteCycles()
    {
        var forward = CreateSnapshot(
            CreateQuest("part-2", "Gunsmith - Part 2", prerequisiteQuestIds: ["part-1"]),
            CreateQuest("part-1", "Gunsmith - Part 1", prerequisiteQuestIds: ["part-2"]));
        var reverse = CreateSnapshot(
            CreateQuest("part-1", "Gunsmith - Part 1", prerequisiteQuestIds: ["part-2"]),
            CreateQuest("part-2", "Gunsmith - Part 2", prerequisiteQuestIds: ["part-1"]));

        var forwardOrder = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(forward, static _ => null);
        var reverseOrder = QuestBoardProgressGunsmithViewRenderer.BuildQuestList(reverse, static _ => null);

        Assert.Equal(["part-1", "part-2"], forwardOrder.Select(static quest => quest.Quest.QuestId));
        Assert.Equal(forwardOrder.Select(static quest => quest.Quest.QuestId), reverseOrder.Select(static quest => quest.Quest.QuestId));
    }

    [Fact]
    public void RendererOmitsPartBadgesAndUsesACompactSpecificationTable()
    {
        var assembly = new QuestWeaponAssemblyRequirementDto(
            ["weapon"],
            [],
            [],
            new QuestNumericComparisonDto(">=", 60),
            new QuestNumericComparisonDto(">=", 45),
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null);
        var objective = CreateObjective("objective", "condition", "Build it") with { WeaponAssembly = assembly };
        var snapshot = CreateSnapshot(CreateQuest("part-1", "Gunsmith - Part 1", [objective]));
        var context = CreateContext(snapshot);
        var html = new StringBuilder();

        QuestBoardProgressGunsmithViewRenderer.Render(html, context);

        var rendered = html.ToString();
        Assert.DoesNotContain("qbGunsmithPartTag", rendered, StringComparison.Ordinal);
        Assert.Contains("<table class=\"qbItemSubTable qbGunsmithSpecTable\"><tbody>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Build specifications", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Specification</th>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Requirement</th>", rendered, StringComparison.Ordinal);
        Assert.Contains("<th scope=\"row\">Durability</th><td>At least 60%", rendered, StringComparison.Ordinal);
        Assert.Contains("qbQuestPaneDetailHeadingLine", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Series progress", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Specifications come from", rendered, StringComparison.Ordinal);
    }

    private static QuestTreeIndexResponseDto CreateSnapshot(params QuestBranchDto[] quests)
    {
        return new QuestTreeIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, quests.Length, 0, 0),
            Traders: [new QuestTreeTraderDto("mechanic", "Mechanic", quests)]);
    }

    private static RenderContext CreateContext(QuestTreeIndexResponseDto snapshot)
        => RenderContext.ForQuestBoardPage(
            bodyClass: "view-progress",
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: false,
            hideLocked: false,
            snapshot: snapshot,
            allRows: Array.Empty<Row>(),
            rows: Array.Empty<Row>(),
            viewSelection: QuestBoardViewSelection.Parse("progress", "gunsmith"),
            trader: null,
            map: null,
            traderIds: Array.Empty<string>(),
            traderNameById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            mapIds: Array.Empty<string>(),
            hasUnresolvedMapBucket: false,
            mapDisplayName: static value => value,
            globalLocaleValue: static key => key == "weapon Name" ? "Test weapon" : null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private static QuestBranchDto CreateQuest(
        string questId,
        string title,
        IReadOnlyList<QuestConditionNodeDto>? objectives = null,
        int? minLevel = 1,
        IReadOnlyList<string>? prerequisiteQuestIds = null)
    {
        return new QuestBranchDto(
            QuestId: questId,
            QuestName: title,
            Title: title,
            TraderId: "mechanic",
            MinLevel: minLevel,
            RequiredSide: "Pmc",
            PrerequisiteQuestIds: prerequisiteQuestIds ?? [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Success",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: objectives ?? [],
            FailConditions: [],
            FailRules: []);
    }

    private static QuestConditionNodeDto CreateObjective(
        string objectiveId,
        string conditionId,
        string? conditionText,
        List<QuestConditionNodeDto>? children = null)
    {
        return new QuestConditionNodeDto(
            ObjectiveId: objectiveId,
            ConditionId: conditionId,
            RootConditionId: conditionId,
            QuestId: "localized",
            Map: null,
            QuestType: null,
            TargetQuestId: null,
            ConditionText: conditionText,
            RequiredCount: null,
            RequiredItems: null,
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: children ?? []);
    }
}
