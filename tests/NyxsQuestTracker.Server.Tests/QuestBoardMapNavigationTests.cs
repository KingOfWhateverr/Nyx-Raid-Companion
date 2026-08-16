using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardMapNavigationTests
{
    [Fact]
    public void MapNavigationSeparatesActivitiesFromLocationsAndKeepsModdedMaps()
    {
        var writer = new HtmlWriter();

        QuestBoardHeaderRenderer.Render(writer, CreateMapContext(selectedMap: "future_modded_location"));

        var html = writer.ToString();
        Assert.Contains("class=\"qbMapActivityRail\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapLocationRail\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Activity filters\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Location filters\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Activities<", html, StringComparison.Ordinal);
        Assert.DoesNotContain(">Locations<", html, StringComparison.Ordinal);
        Assert.DoesNotContain("qbMapNavHeading", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Quest status at a glance", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapActivityChip\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapActivityChip is-diagnostic\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapLocationCard is-fallback active\"", html, StringComparison.Ordinal);
        Assert.Contains("map=future_modded_location", html, StringComparison.Ordinal);
        Assert.Contains("aria-current=\"page\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("role=\"listbox\" aria-label=\"Map filter\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void MapNavigationCountsDistinctQuestsAndPreservesVisibilityFlags()
    {
        var writer = new HtmlWriter();

        QuestBoardHeaderRenderer.Render(writer, CreateMapContext(selectedMap: null));

        var html = writer.ToString();
        Assert.Contains("aria-label=\"All, 6 quests\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Customs, 1 quest\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Any Location, 1 quest\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Unresolved, 1 quest\"", html, StringComparison.Ordinal);
        Assert.Contains(
            "/questboard/?view=map&amp;hideCompleted=1&amp;hideLocked=0&amp;map=bigmap",
            html,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MapNavigationStylesAreIncludedInThePageBundle()
    {
        Assert.Contains(".qbMapActivityChip", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains(".qbMapLocationRail", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains("grid-auto-flow: column", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains("focus-visible", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains("line-height: 1.35", QuestBoardPageCss.Css, StringComparison.Ordinal);
        Assert.Contains("padding-bottom: 1px", QuestBoardPageCss.Css, StringComparison.Ordinal);
    }

    [Fact]
    public void TraderNavigationUsesTheMapCardStyleAndCountsDistinctQuests()
    {
        var writer = new HtmlWriter();

        QuestBoardHeaderRenderer.Render(writer, CreateTraderContext(selectedTrader: "prapor"));

        var html = writer.ToString();
        Assert.Contains("class=\"qbMapNav qbTraderNav\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapLocationRail qbTraderLocationRail\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"qbMapLocationCard qbTraderLocationCard active\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"All traders, 2 quests\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Prapor, 1 quest\"", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Therapist, 1 quest\"", html, StringComparison.Ordinal);
        Assert.Contains(
            "/questboard/?view=trader&amp;hideCompleted=1&amp;hideLocked=0&amp;trader=prapor",
            html,
            StringComparison.Ordinal);
        Assert.DoesNotContain("qbPickBar", html, StringComparison.Ordinal);
    }

    private static RenderContext CreateMapContext(string? selectedMap)
    {
        var rows = new List<Row>
        {
            CreateRow("q-any", "any", new MapRefDto(MapConstants.AnyLocationId, MapConstants.AnyLocationName, MapSource.RuleBased)),
            CreateRow("q-skill", "skill", new MapRefDto(MapConstants.SkillId, MapConstants.SkillName, MapSource.RuleBased)),
            CreateRow("q-customs", "customs-1", new MapRefDto("bigmap", "Customs", MapSource.LocationId)),
            CreateRow("q-customs", "customs-2", new MapRefDto("bigmap", "Customs", MapSource.LocationId)),
            CreateRow("q-modded", "modded", new MapRefDto("future_modded_location", "Northstar", MapSource.LocationId)),
            CreateRow("q-no-map", "no-map", new MapRefDto(MapConstants.NoMapId, MapConstants.NoMapName, MapSource.RuleBased)),
            CreateRow("q-unresolved", "unresolved", null),
        };

        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(0, 0, 0, 0),
            Traders: []);

        return RenderContext.ForQuestBoardPage(
            bodyClass: "view-map",
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: true,
            hideLocked: false,
            snapshot: snapshot,
            allRows: rows,
            rows: rows,
            viewSelection: QuestBoardViewSelection.Parse("map", null),
            trader: null,
            map: selectedMap,
            traderIds: [],
            traderNameById: new Dictionary<string, string>(),
            mapIds:
            [
                MapConstants.AnyLocationId,
                MapConstants.SkillId,
                "bigmap",
                "future_modded_location",
                MapConstants.NoMapId,
            ],
            hasUnresolvedMapBucket: true,
            mapDisplayName: MapName,
            globalLocaleValue: static _ => null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>());
    }

    private static RenderContext CreateTraderContext(string? selectedTrader)
    {
        var rows = new List<Row>
        {
            CreateRow("prapor-quest", "prapor-1", null, "prapor", "Prapor"),
            CreateRow("prapor-quest", "prapor-2", null, "prapor", "Prapor"),
            CreateRow("therapist-quest", "therapist-1", null, "therapist", "Therapist"),
        };
        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(2, 2, 0, 0),
            Traders: []);

        return RenderContext.ForQuestBoardPage(
            bodyClass: "view-trader",
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: true,
            hideLocked: false,
            snapshot: snapshot,
            allRows: rows,
            rows: rows,
            viewSelection: QuestBoardViewSelection.Parse("trader", null),
            trader: selectedTrader,
            map: null,
            traderIds: ["prapor", "therapist"],
            traderNameById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["prapor"] = "Prapor",
                ["therapist"] = "Therapist",
            },
            mapIds: [],
            hasUnresolvedMapBucket: false,
            mapDisplayName: static value => value,
            globalLocaleValue: static _ => null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["prapor"] = "data:image/png;base64,prapor",
                ["therapist"] = "data:image/png;base64,therapist",
            });
    }

    private static Row CreateRow(
        string questId,
        string objectiveId,
        MapRefDto? map,
        string traderId = "trader",
        string traderName = "Trader")
    {
        var quest = new QuestBranchDto(
            QuestId: questId,
            QuestName: questId,
            Title: questId,
            TraderId: traderId,
            MinLevel: 1,
            RequiredSide: "Any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "AvailableForStart",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [],
            FailConditions: [],
            FailRules: []);
        var objective = new QuestConditionNodeDto(
            ObjectiveId: objectiveId,
            ConditionId: objectiveId,
            RootConditionId: objectiveId,
            QuestId: questId,
            Map: map,
            QuestType: null,
            TargetQuestId: null,
            ConditionText: objectiveId,
            RequiredCount: null,
            RequiredItems: null,
            CompletionState: "Success",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

        return new Row(
            new QuestTreeTraderDto(traderId, traderName, []),
            quest,
            objective,
            Order: 0,
            Depth: 0,
            ObjectiveNumber: "1",
            IsOptional: false,
            IsGated: false,
            IsGating: false,
            UnlocksCount: 0,
            GatedByConditionIds: [],
            UnlocksConditionIds: []);
    }

    private static string MapName(string id)
        => id switch
        {
            MapConstants.AnyLocationId => MapConstants.AnyLocationName,
            MapConstants.SkillId => MapConstants.SkillName,
            MapConstants.NoMapId => MapConstants.NoMapName,
            "bigmap" => "Customs",
            "future_modded_location" => "Northstar",
            _ => id,
        };
}
