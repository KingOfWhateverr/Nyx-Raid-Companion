using System;
using System.Collections.Generic;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Traders;
using NyxsQuestTracker.Server.Web;
using NyxsQuestTracker.Server.Localization;
using Xunit;

namespace NyxsQuestTracker.RendererTests;

#pragma warning disable CS1591

public sealed class QuestBoardRendererSmokeTests
{
    private static (MapLocaleResolver MapLocale, TraderLocaleResolver TraderLocale) CreateLocaleResolvers()
    {
        // Snapshot tests run without an SPT DB present. Provide a minimal in-memory locale catalog
        // that matches the historical renderer outputs.
        var locale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Maps (global locale keys)
            ["bigmap"] = "Customs",
            ["factory4_day"] = "Factory (Day)",
            ["factory4_night"] = "Factory (Night)",
            ["woods"] = "Woods",
            ["interchange"] = "Interchange",
            ["shoreline"] = "Shoreline",
            ["rezervbase"] = "Reserve",
            ["lighthouse"] = "Lighthouse",
            ["tarkovstreets"] = "Streets of Tarkov",
            ["laboratory"] = "The Lab",
            ["Sandbox"] = "Ground Zero",

            // Traders ("<id> Nickname")
            [$"{TraderIdentityRegistry.Prapor} Nickname"] = "Prapor",
            [$"{TraderIdentityRegistry.Therapist} Nickname"] = "Therapist",
            [$"{TraderIdentityRegistry.Skier} Nickname"] = "Skier",
            [$"{TraderIdentityRegistry.Peacekeeper} Nickname"] = "Peacekeeper",
            [$"{TraderIdentityRegistry.Mechanic} Nickname"] = "Mechanic",
            [$"{TraderIdentityRegistry.Ragman} Nickname"] = "Ragman",
            [$"{TraderIdentityRegistry.Jaeger} Nickname"] = "Jaeger",
            [$"{TraderIdentityRegistry.Fence} Nickname"] = "Fence",
            [$"{TraderIdentityRegistry.Lightkeeper} Nickname"] = "Lightkeeper",
            [$"{TraderIdentityRegistry.BtrDriver} Nickname"] = "BTR Driver",
            [$"{TraderIdentityRegistry.Ref} Nickname"] = "Ref",
        };

        IGlobalLocaleCatalog catalog = new InMemoryLocaleCatalog(locale);
        return (new MapLocaleResolver(catalog), new TraderLocaleResolver(catalog));
    }

    private static TraderAvatarResolver CreateAvatarResolver()
        => new();

    [Fact]
    public void QuestBoard_Default_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard",
            snapshot: SnapshotFixtures.EmptySnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_default", html);
    }

    [Fact]
    public void QuestBoard_Default_DenseMode_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?dense=1",
            snapshot: SnapshotFixtures.EmptySnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_default_dense", html);
    }

    [Fact]
    public void QuestBoard_Items_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=items",
            snapshot: SnapshotFixtures.EmptySnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_items", html);
    }

    [Fact]
    public void QuestBoard_GlobalGraph_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=globalgraph",
            snapshot: SnapshotFixtures.EmptySnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_globalgraph", html);
    }

    [Fact]
    public void Settings_MatchesSnapshot()
    {
        var html = QuestBoardSettingsPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard/settings",
            state: SnapshotFixtures.IdleState());

        SnapshotAssert.Match("settings", html);
    }

    [Fact]
    public void QuestBoard_TinySnapshot_Default_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard",
            snapshot: SnapshotFixtures.TinySnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_default_tiny", html);
    }


    [Fact]
    public void QuestBoard_ByTrader_MultiTraderOrdering_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=bytrader",
            snapshot: SnapshotFixtures.MultiTraderOrderingSnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_bytrader_multi", html);
    }

    [Fact]
    public void QuestBoard_ByMap_MapEdgeCases_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=bymap",
            snapshot: SnapshotFixtures.MapEdgeCasesSnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_bymap_edgecases", html);
    }

    [Fact]
    public void QuestBoard_Items_AnyOfGroups_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=items",
            snapshot: SnapshotFixtures.ItemsAnyOfSnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_items_anyof", html);
    }


    [Fact]
    public void QuestBoard_MapFilter_Unresolved_DoesNotIncludeIdsOnlyMappedObjectives()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();

        var mapFromIdsOnly = new MapRefDto(
            Id: null,
            Name: null,
            Source: MapSource.MultipleMaps,
            Ids: new[] { "bigmap", "woods" },
            Names: new[] { "Customs", "Woods" });

        var objective = new QuestConditionNodeDto(
            ObjectiveId: "obj_ids_only",
            ConditionId: "obj_ids_only_cond",
            RootConditionId: "obj_ids_only_root",
            QuestId: "q_ids_only",
            Map: mapFromIdsOnly,
            QuestType: "Visit",
            ConditionText: "Visit either Customs or Woods",
            RequiredItems: null,
            CompletionState: "NotStarted",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());

        var quest = new QuestBranchDto(
            QuestId: "q_ids_only",
            Title: "IDs Only Mapping",
            TraderId: "trader_mechanic",
            MinLevel: 1,
            RequiredSide: "Any",
            PrerequisiteQuestIds: Array.Empty<string>(),
            Rewards: Array.Empty<QuestRewardDto>(),
            CompletionState: "NotStarted",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: Array.Empty<QuestLinkDtoV2>(),
            UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
            LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
            Objectives: new[] { objective },
            FailConditions: Array.Empty<QuestConditionNodeDto>());

        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 1, 1, 0),
            Traders: new[] { new QuestTreeTraderDto("trader_mechanic", "Mechanic", new[] { quest }) });

        var unresolvedHtml = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=map&map=__unresolved__",
            snapshot: snapshot,
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        Assert.DoesNotContain("IDs Only Mapping", unresolvedHtml, StringComparison.Ordinal);
    }


    [Fact]
    public void QuestBoard_TraderView_IdsOnlyMap_DoesNotRenderUnresolvedLabel()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();

        var mapFromIdsOnly = new MapRefDto(
            Id: null,
            Name: null,
            Source: MapSource.MultipleMaps,
            Ids: new[] { "bigmap", "woods" },
            Names: new[] { "Customs", "Woods" });

        var objective = new QuestConditionNodeDto(
            ObjectiveId: "obj_ids_only_trader",
            ConditionId: "obj_ids_only_trader_cond",
            RootConditionId: "obj_ids_only_trader_root",
            QuestId: "q_ids_only_trader",
            Map: mapFromIdsOnly,
            QuestType: "Visit",
            ConditionText: "Visit either Customs or Woods",
            RequiredItems: null,
            CompletionState: "NotStarted",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: Array.Empty<string>(),
            Children: new List<QuestConditionNodeDto>());

        var quest = new QuestBranchDto(
            QuestId: "q_ids_only_trader",
            Title: "IDs Only Trader Mapping",
            TraderId: "trader_mechanic",
            MinLevel: 1,
            RequiredSide: "Any",
            PrerequisiteQuestIds: Array.Empty<string>(),
            Rewards: Array.Empty<QuestRewardDto>(),
            CompletionState: "NotStarted",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: Array.Empty<QuestLinkDtoV2>(),
            UnlockedBy: Array.Empty<QuestLinkDtoV2>(),
            LinkedOtherTraderQuests: Array.Empty<QuestLinkDtoV2>(),
            Objectives: new[] { objective },
            FailConditions: Array.Empty<QuestConditionNodeDto>());

        var snapshot = new QuestTreeIndexResponseDto(
            ApiVersion: "test",
            IndexVersion: "test",
            GeneratedAtUtc: "2000-01-01T00:00:00Z",
            BuildDurationMs: 0,
            Stats: new QuestTreeIndexStatsDto(1, 1, 1, 0),
            Traders: new[] { new QuestTreeTraderDto("trader_mechanic", "Mechanic", new[] { quest }) });

        var traderHtml = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=trader",
            snapshot: snapshot,
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        Assert.Contains("Customs / Woods", traderHtml, StringComparison.Ordinal);
        Assert.DoesNotContain(">Unresolved</td>", traderHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void QuestBoard_GlobalGraph_DeepAndCollector_MatchesSnapshot()
    {
        var (mapLocale, traderLocale) = CreateLocaleResolvers();
        var traderAvatars = CreateAvatarResolver();
        var html = QuestBoardPageRenderer.Render(
            url: "https://127.0.0.1:6969/questboard?view=globalgraph",
            snapshot: SnapshotFixtures.GlobalGraphDeepSnapshot(),
            mapLocale: mapLocale,
            traderLocale: traderLocale,
            traderAvatars: traderAvatars);

        SnapshotAssert.Match("questboard_globalgraph_deep", html);
    }
}

internal sealed class InMemoryLocaleCatalog : IGlobalLocaleCatalog
{
    private readonly IReadOnlyDictionary<string, string> _entries;

    public InMemoryLocaleCatalog(IReadOnlyDictionary<string, string> entries)
    {
        _entries = entries;
    }

    public bool TryGet(string key, out string value)
        => _entries.TryGetValue(key, out value!);
}

#pragma warning restore CS1591
