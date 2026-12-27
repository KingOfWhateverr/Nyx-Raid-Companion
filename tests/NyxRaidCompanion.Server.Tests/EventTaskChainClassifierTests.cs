using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class EventTaskChainClassifierTests
{
    [Fact]
    public void ClassifyWalksDescendantsWithoutPullingInGateAncestors()
    {
        var result = EventTaskChainClassifier.Classify(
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
            result.MetadataByTaskId.Keys);
        Assert.False(result.MetadataByTaskId["event-child"].IsOfferGate);
        Assert.True(result.MetadataByTaskId["event-gate"].IsOfferGate);
        Assert.DoesNotContain("before-event", result.MetadataByTaskId.Keys);
    }

    [Fact]
    public void ClassifyUnionsOverlappingGateClosuresIntoOneAtomicComponent()
    {
        var result = EventTaskChainClassifier.Classify(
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

        foreach (var metadata in result.MetadataByTaskId.Values)
        {
            Assert.Equal(["gate-a", "gate-b"], metadata.GateTaskIds);
            Assert.Equal(["christmas", "halloween"], metadata.Categories);
        }

        Assert.True(result.MetadataByTaskId["gate-a"].IsOfferGate);
        Assert.True(result.MetadataByTaskId["gate-b"].IsOfferGate);
        Assert.False(result.MetadataByTaskId["shared"].IsOfferGate);
    }

    [Fact]
    public void LegacyIdsOutsideInjectedClosureBecomeAdditionalGates()
    {
        var result = EventTaskChainClassifier.Classify(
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

        Assert.Equal(["injected"], result.MetadataByTaskId["injected-child"].GateTaskIds);
        Assert.False(result.MetadataByTaskId["injected-child"].IsOfferGate);
        Assert.Equal(["mortarStrikes"], result.MetadataByTaskId["injected"].Categories);

        Assert.Equal(["legacy-root"], result.MetadataByTaskId["legacy-child"].GateTaskIds);
        Assert.True(result.MetadataByTaskId["legacy-root"].IsOfferGate);
        Assert.Equal(["christmas"], result.MetadataByTaskId["legacy-child"].Categories);
    }

    [Fact]
    public void ExplicitHintsOverrideInjectedAndLegacyCategoriesAcrossComponent()
    {
        var result = EventTaskChainClassifier.Classify(
            [Node("gate"), Node("child", "gate")],
            Snapshot(
                injected: [Gate("gate", "general")],
                hints:
                [
                    LegacyHint("child", "mortarStrikes"),
                    ExplicitHint("child", "halloween")
                ]));

        Assert.Equal(["halloween"], result.MetadataByTaskId["gate"].Categories);
        Assert.Equal(["halloween"], result.MetadataByTaskId["child"].Categories);
    }

    [Fact]
    public void NonGeneralLegacyHintsOverrideDefaultsAndRemainASortedUnion()
    {
        var result = EventTaskChainClassifier.Classify(
            [Node("gate"), Node("left", "gate"), Node("right", "gate")],
            Snapshot(
                injected: [Gate("gate", "general")],
                hints:
                [
                    LegacyHint("gate", "general"),
                    LegacyHint("right", "halloween"),
                    LegacyHint("left", "christmas")
                ]));

        Assert.Equal(["christmas", "halloween"], result.MetadataByTaskId["gate"].Categories);
    }

    [Fact]
    public void AdditionalGatesAreClassifiedWithoutInjectedGates()
    {
        var result = EventTaskChainClassifier.Classify(
            [Node("added-gate"), Node("added-child", "added-gate")],
            Snapshot(additional: [Gate("added-gate", "christmas")]));

        Assert.True(result.MetadataByTaskId["added-gate"].IsOfferGate);
        Assert.Equal(["added-gate"], result.MetadataByTaskId["added-child"].GateTaskIds);
        Assert.Equal(["christmas"], result.MetadataByTaskId["added-child"].Categories);
    }

    [Fact]
    public void ClassificationIsOrderIndependentAndCycleSafe()
    {
        var first = EventTaskChainClassifier.Classify(
            [Node("cycle-a", "cycle-b"), Node("cycle-b", "cycle-a"), Node("tail", "cycle-b")],
            Snapshot(
                revision: "revision-1",
                injected: [Gate("cycle-a", "GENERAL")],
                hints: [LegacyHint("tail", "Mortar Strikes")]));
        var second = EventTaskChainClassifier.Classify(
            [Node("tail", "cycle-b"), Node("cycle-b", "cycle-a"), Node("cycle-a", "cycle-b")],
            Snapshot(
                revision: "revision-1",
                injected: [Gate("cycle-a", "general")],
                hints: [LegacyHint("tail", "mortar-strikes")]));

        Assert.Equal("revision-1", first.Revision);
        Assert.Equal(first.MetadataByTaskId.Keys, second.MetadataByTaskId.Keys);
        foreach (var taskId in first.MetadataByTaskId.Keys)
        {
            Assert.Equal(first.MetadataByTaskId[taskId].IsOfferGate, second.MetadataByTaskId[taskId].IsOfferGate);
            Assert.Equal(first.MetadataByTaskId[taskId].GateTaskIds, second.MetadataByTaskId[taskId].GateTaskIds);
            Assert.Equal(first.MetadataByTaskId[taskId].Categories, second.MetadataByTaskId[taskId].Categories);
        }

        Assert.Equal(["cycle-a", "cycle-b", "tail"], first.MetadataByTaskId.Keys);
        Assert.Equal(["mortarStrikes"], first.MetadataByTaskId["cycle-a"].Categories);
    }

    private static EventTaskGraphNode Node(string taskId, params string[] prerequisites)
        => new(taskId, prerequisites);

    private static EventTaskGateDefinition Gate(string taskId, params string[] categories)
        => new(taskId, categories);

    private static EventTaskCategoryHint LegacyHint(string taskId, string category)
        => new(taskId, category, EventTaskCategoryHintSource.Legacy);

    private static EventTaskCategoryHint ExplicitHint(string taskId, string category)
        => new(taskId, category, EventTaskCategoryHintSource.Explicit);

    private static EventTaskClassificationSnapshot Snapshot(
        string revision = "test-revision",
        IReadOnlyList<EventTaskGateDefinition>? injected = null,
        IReadOnlyList<EventTaskGateDefinition>? additional = null,
        IReadOnlyList<EventTaskCategoryHint>? hints = null)
        => new(
            revision,
            injected ?? [],
            additional ?? [],
            hints ?? []);
}
