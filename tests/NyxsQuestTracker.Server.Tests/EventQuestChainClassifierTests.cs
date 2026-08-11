using NyxsQuestTracker.Server.Indexing;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class EventQuestChainClassifierTests
{
    [Fact]
    public void ClassifyWalksDescendantsWithoutPullingInGateAncestors()
    {
        var result = EventQuestChainClassifier.Classify(
            [
                Node("before-event"),
                Node("event-gate", "before-event"),
                Node("event-child", "event-gate"),
                Node("event-grandchild", "event-child"),
                Node("unrelated")
            ],
            Snapshot(injected: [Gate("event-gate", "general")]));

        Assert.Equal(
            ["event-child", "event-gate", "event-grandchild"],
            result.MetadataByQuestId.Keys);
        Assert.False(result.MetadataByQuestId["event-child"].IsOfferGate);
        Assert.True(result.MetadataByQuestId["event-gate"].IsOfferGate);
        Assert.DoesNotContain("before-event", result.MetadataByQuestId.Keys);
    }

    [Fact]
    public void ClassifyUnionsOverlappingGateClosuresIntoOneAtomicComponent()
    {
        var result = EventQuestChainClassifier.Classify(
            [
                Node("gate-a"),
                Node("gate-b"),
                Node("shared", "gate-a", "gate-b"),
                Node("tail", "shared")
            ],
            Snapshot(injected:
            [
                Gate("gate-b", "halloween"),
                Gate("gate-a", "christmas")
            ]));

        foreach (var metadata in result.MetadataByQuestId.Values)
        {
            Assert.Equal(["gate-a", "gate-b"], metadata.GateQuestIds);
            Assert.Equal(["christmas", "halloween"], metadata.Categories);
        }

        Assert.True(result.MetadataByQuestId["gate-a"].IsOfferGate);
        Assert.True(result.MetadataByQuestId["gate-b"].IsOfferGate);
        Assert.False(result.MetadataByQuestId["shared"].IsOfferGate);
    }

    [Fact]
    public void LegacyIdsOutsideInjectedClosureBecomeAdditionalGates()
    {
        var result = EventQuestChainClassifier.Classify(
            [
                Node("injected"),
                Node("injected-child", "injected"),
                Node("legacy-root"),
                Node("legacy-child", "legacy-root")
            ],
            Snapshot(
                injected: [Gate("injected", "general")],
                hints:
                [
                    LegacyHint("injected-child", "mortarStrikes"),
                    LegacyHint("legacy-root", "christmas")
                ]));

        Assert.Equal(["injected"], result.MetadataByQuestId["injected-child"].GateQuestIds);
        Assert.False(result.MetadataByQuestId["injected-child"].IsOfferGate);
        Assert.Equal(["mortarStrikes"], result.MetadataByQuestId["injected"].Categories);

        Assert.Equal(["legacy-root"], result.MetadataByQuestId["legacy-child"].GateQuestIds);
        Assert.True(result.MetadataByQuestId["legacy-root"].IsOfferGate);
        Assert.Equal(["christmas"], result.MetadataByQuestId["legacy-child"].Categories);
    }

    [Fact]
    public void ExplicitHintsOverrideInjectedAndLegacyCategoriesAcrossComponent()
    {
        var result = EventQuestChainClassifier.Classify(
            [Node("gate"), Node("child", "gate")],
            Snapshot(
                injected: [Gate("gate", "general")],
                hints:
                [
                    LegacyHint("child", "mortarStrikes"),
                    ExplicitHint("child", "halloween")
                ]));

        Assert.Equal(["halloween"], result.MetadataByQuestId["gate"].Categories);
        Assert.Equal(["halloween"], result.MetadataByQuestId["child"].Categories);
    }

    [Fact]
    public void NonGeneralLegacyHintsOverrideDefaultsAndRemainASortedUnion()
    {
        var result = EventQuestChainClassifier.Classify(
            [Node("gate"), Node("left", "gate"), Node("right", "gate")],
            Snapshot(
                injected: [Gate("gate", "general")],
                hints:
                [
                    LegacyHint("gate", "general"),
                    LegacyHint("right", "halloween"),
                    LegacyHint("left", "christmas")
                ]));

        Assert.Equal(["christmas", "halloween"], result.MetadataByQuestId["gate"].Categories);
    }

    [Fact]
    public void AdditionalGatesAreClassifiedWithoutInjectedGates()
    {
        var result = EventQuestChainClassifier.Classify(
            [Node("added-gate"), Node("added-child", "added-gate")],
            Snapshot(additional: [Gate("added-gate", "christmas")]));

        Assert.True(result.MetadataByQuestId["added-gate"].IsOfferGate);
        Assert.Equal(["added-gate"], result.MetadataByQuestId["added-child"].GateQuestIds);
        Assert.Equal(["christmas"], result.MetadataByQuestId["added-child"].Categories);
    }

    [Fact]
    public void ClassificationIsDeterministicAndCycleSafe()
    {
        var first = EventQuestChainClassifier.Classify(
            [Node("cycle-a", "cycle-b"), Node("cycle-b", "cycle-a"), Node("tail", "cycle-b")],
            Snapshot(
                revision: "revision-1",
                injected: [Gate("cycle-a", "GENERAL")],
                hints: [LegacyHint("tail", "Mortar Strikes")]));
        var second = EventQuestChainClassifier.Classify(
            [Node("tail", "cycle-b"), Node("cycle-b", "cycle-a"), Node("cycle-a", "cycle-b")],
            Snapshot(
                revision: "revision-1",
                injected: [Gate("cycle-a", "general")],
                hints: [LegacyHint("tail", "mortar-strikes")]));

        Assert.Equal("revision-1", first.Revision);
        Assert.Equal(first.MetadataByQuestId.Keys, second.MetadataByQuestId.Keys);
        foreach (var questId in first.MetadataByQuestId.Keys)
        {
            Assert.Equal(first.MetadataByQuestId[questId].IsOfferGate, second.MetadataByQuestId[questId].IsOfferGate);
            Assert.Equal(first.MetadataByQuestId[questId].GateQuestIds, second.MetadataByQuestId[questId].GateQuestIds);
            Assert.Equal(first.MetadataByQuestId[questId].Categories, second.MetadataByQuestId[questId].Categories);
        }

        Assert.Equal(["cycle-a", "cycle-b", "tail"], first.MetadataByQuestId.Keys);
        Assert.Equal(["mortarStrikes"], first.MetadataByQuestId["cycle-a"].Categories);
    }

    private static EventQuestGraphNode Node(string questId, params string[] prerequisites)
        => new(questId, prerequisites);

    private static EventQuestGateDefinition Gate(string questId, params string[] categories)
        => new(questId, categories);

    private static EventQuestCategoryHint LegacyHint(string questId, string category)
        => new(questId, category, EventQuestCategoryHintSource.Legacy);

    private static EventQuestCategoryHint ExplicitHint(string questId, string category)
        => new(questId, category, EventQuestCategoryHintSource.Explicit);

    private static EventQuestClassificationSnapshot Snapshot(
        string revision = "test-revision",
        IReadOnlyList<EventQuestGateDefinition>? injected = null,
        IReadOnlyList<EventQuestGateDefinition>? additional = null,
        IReadOnlyList<EventQuestCategoryHint>? hints = null)
        => new(
            revision,
            injected ?? [],
            additional ?? [],
            hints ?? []);
}
