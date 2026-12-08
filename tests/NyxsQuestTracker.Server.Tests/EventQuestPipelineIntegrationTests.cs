using System.Reflection;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Traders;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class EventQuestPipelineIntegrationTests
{
    private static readonly QuestEventMetadataDto EventMetadata = new(
        IsOfferGate: false,
        GateQuestIds: ["event-gate"],
        Categories: ["general"]);

    [Fact]
    public void PreparedGraphUsesOnlyDistinctPrerequisiteLinks()
    {
        var prepared = new QuestPreparedDefinitionBuildModel(
            CreateDefinition("event-descendant"),
            ["event-gate", "EVENT-GATE"]);

        var node = Assert.Single(QuestIndexBuilder.BuildEventQuestGraphNodes([prepared]));

        Assert.Equal("event-descendant", node.QuestId);
        Assert.Equal(["event-gate"], node.PrerequisiteQuestIds, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void HiddenMalformedQuestCannotFailTheTolerantEventGraphPass()
    {
        var warnings = new List<string>();
        var serializationAttempt = 0;
        var prerequisites = QuestIndexBuilder.ExtractEventPrerequisiteQuestIds(
            "hidden-usec-quest",
            [null, new object(), new object()],
            _ =>
            {
                serializationAttempt++;
                if (serializationAttempt == 1)
                {
                    throw new InvalidOperationException("malformed mod condition");
                }

                using var document = JsonDocument.Parse(
                    """{"conditionType":"Quest","target":"event-gate","status":[4]}""");
                return document.RootElement.Clone();
            },
            warnings);

        Assert.Equal(["event-gate"], prerequisites);
        Assert.Equal(2, warnings.Count);
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            requiredSide: "usec",
            profileSide: "bear",
            eventMetadata: null,
            new QuestVisibilityStore.QuestVisibilitySettingsDto(true, true, true, true, true)));
    }

    [Fact]
    public void EventMetadataChangesIndexContentHash()
    {
        var stats = new QuestIndexStatsDto(1, 0, 0);
        var ordinary = CreateIndexQuest(eventMetadata: null);
        var eventQuest = CreateIndexQuest(EventMetadata);

        var ordinaryHash = QuestIndexBuilder.ComputeContentHash("1", stats, [ordinary]);
        var eventHash = QuestIndexBuilder.ComputeContentHash("1", stats, [eventQuest]);

        Assert.NotEqual(ordinaryHash, eventHash);
    }

    [Fact]
    public void TreeProjectionPreservesEventMetadata()
    {
        var source = CreateIndexQuest(EventMetadata);
        var index = new QuestIndexResponseDto(
            ApiVersion: "1",
            IndexVersion: "event-index",
            GeneratedAtUtc: DateTimeOffset.UnixEpoch.ToString("O"),
            BuildDurationMs: 0,
            Stats: new QuestIndexStatsDto(1, 0, 0),
            Quests: [source]);

        var tree = CreateTreeBuilder().BuildTreeFromIndex(index, buildDurationMs: 0);
        var branch = Assert.Single(Assert.Single(tree.Traders).Quests);

        Assert.Equal("2", tree.ApiVersion);
        Assert.Equal(EventMetadata, branch.Event);
    }

    [Fact]
    public void EveryQuestBadgeProjectionUsesTreeMetadata()
    {
        const string derivedQuestId = "derived-event-not-in-static-catalog";
        var branch = CreateBranch(derivedQuestId, EventMetadata);
        var trader = new QuestTreeTraderDto("trader", "Trader", [branch]);
        var objective = CreateConditionNode(derivedQuestId);
        var row = new Row(trader, branch, objective, 0, 0, "1", false, false, false, 0, [], []);
        var questById = new Dictionary<string, QuestBranchDto>(StringComparer.OrdinalIgnoreCase)
        {
            [derivedQuestId] = branch
        };
        var dependents = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var labels = new QuestPaneSectionLabelsModel("Prerequisites", "Fail", "Starting", "Rewards", "{0}/{1}");

        var listItem = QuestBoardQuestListItemFactory.CreateNormal([row], derivedQuestId, "Any", static _ => null);
        var detail = QuestBoardQuestDetailFactory.CreateNormal(
            [row],
            derivedQuestId,
            [new QuestBoardQuestObjectiveLineModel("objective", "condition", "1", null, "Do it", false, false, false)],
            questById,
            dependents,
            labels,
            static _ => false,
            static _ => null);

        var graphQuest = new GraphQuest(
            derivedQuestId, "Derived event", "trader", "Trader", 1, [], null, null, EventMetadata);
        var graph = new GraphBuildData(
            new Dictionary<string, GraphQuest>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = graphQuest },
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = [] },
            [derivedQuestId],
            0,
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = [] },
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = [] },
            new Dictionary<string, GraphNodePlacementPlan>(StringComparer.OrdinalIgnoreCase)
            {
                [derivedQuestId] = new(0, GraphNodeRole.Backbone, 0, null)
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
            new Dictionary<int, Dictionary<string, Dictionary<int, List<GraphQuest>>>>());
        var graphNode = Assert.Single(QuestGraphNodeProjector.Build(
            graph,
            new Dictionary<string, (int X, int Y)>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = (0, 0) },
            static _ => null));
        var graphDetail = Assert.Single(QuestGraphDetailFactory.Build(
            [derivedQuestId],
            questById,
            new Dictionary<string, GraphQuest>(StringComparer.OrdinalIgnoreCase) { [derivedQuestId] = graphQuest },
            dependents,
            labels,
            static _ => false,
            static _ => null));

        Assert.True(listItem.IsEventQuest);
        Assert.True(detail.IsEventQuest);
        Assert.True(graphNode.IsEventQuest);
        Assert.True(graphDetail.IsEventQuest);
    }

    private static QuestDefinitionBuildModel CreateDefinition(string questId)
        => new(
            Quest: null!,
            QuestId: questId,
            InternalQuestName: questId,
            NameLocaleKey: questId,
            DisplayQuestName: questId,
            TraderId: "trader",
            DbLocation: null,
            RequiredSide: "any",
            MinLevel: 1,
            StartConditions: [],
            FinishConditions: [],
            FailConditions: []);

    private static QuestIndexQuestDto CreateIndexQuest(QuestEventMetadataDto? eventMetadata)
        => new(
            QuestId: "event-descendant",
            QuestName: "event-descendant",
            NameLocaleKey: "event-descendant name",
            Name: "Event descendant",
            TraderId: "trader",
            TraderName: "Trader",
            DbLocation: null,
            DisplayLocation: new QuestDisplayLocationDto("AnyLocation"),
            MinLevel: 1,
            StartRequirements: [],
            RequiredSide: "any",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            Links: [],
            Status: 0,
            ObjectiveRootCount: 0,
            ObjectiveLeafCount: 0,
            Objectives: [],
            FailObjectives: [],
            FailRules: [],
            Event: eventMetadata);

    private static QuestBranchDto CreateBranch(string questId, QuestEventMetadataDto? eventMetadata)
        => new(
            QuestId: questId,
            QuestName: questId,
            Title: "Derived event",
            TraderId: "trader",
            MinLevel: 1,
            RequiredSide: "any",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Unknown",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [CreateConditionNode(questId)],
            FailConditions: [],
            FailRules: [],
            Event: eventMetadata);

    private static QuestConditionNodeDto CreateConditionNode(string questId)
        => new(
            ObjectiveId: "objective",
            ConditionId: "condition",
            RootConditionId: "condition",
            QuestId: questId,
            Map: null,
            QuestType: "VisitPlace",
            TargetQuestId: null,
            ConditionText: "Do it",
            RequiredCount: 1,
            RequiredItems: null,
            CompletionState: "Unknown",
            ConditionIndex: 0,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: []);

    private static QuestIndexTreeBuilder CreateTreeBuilder()
    {
        var traders = new TradersTable();
        var assortUnlocks = new TraderQuestAssortUnlockIndex(
            traders,
            new TemplateTable
            {
                Character = [],
                CustomisationStorage = [],
                Items = [],
                Prestige = null!,
                Quests = [],
                RepeatableQuests = null!,
                Handbook = null!,
                Customization = [],
                Dialogue = null!,
                Profiles = [],
                Prices = [],
                DefaultEquipmentPresets = [],
                Achievements = [],
                CustomAchievements = [],
                LocationServices = null!,
                MainQuestNotes = [],
                MainQuests = null!,
                QuestChains = null!,
                VariableGroups = [],
                QuestVariables = [],
                SubtitleTracks = [],
                Tapes = [],
                Endings = null!,
                LeagueRanks = []
            },
            static _ => "Trader",
            static id => id,
            static id => id);
        var serviceUnlocks = new TraderQuestServiceUnlockIndex(
            new TraderServiceCatalog(traders),
            static _ => "Trader",
            static (service, _) => service);

        var hideout = new HideoutTable
        {
            Areas = [],
            CustomAreas = [],
            Customisation = null!,
            Production = new HideoutProductionData { Recipes = [], ScavRecipes = [], CultistRecipes = [] },
            Settings = null!,
            Qte = []
        };
        var logger = DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, NoopLoggerProxy>();
        var productionUnlocks = new HideoutQuestProductionUnlockIndex(
            logger,
            new HideoutProductionCatalogFileService(hideout, new JsonUtil([new SptJsonConverterRegistrator()])),
            null!,
            null!);

        return new QuestIndexTreeBuilder(
            new QuestIndexRewardExtractor(null!, null!, null!, null!),
            assortUnlocks,
            serviceUnlocks,
            productionUnlocks);
    }

#pragma warning disable CA1852 // DispatchProxy requires an unsealed proxy base type.
    private class NoopLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }
#pragma warning restore CA1852
}
