using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class HideoutSnapshotVersionTests
{
    [Fact]
    public void CatalogRequirementChangesInvalidateHideoutVersion()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 10);
        var original = ComputeVersion(profile, CreateDefinitions(requiredCount: 2));
        var changed = ComputeVersion(profile, CreateDefinitions(requiredCount: 3));

        Assert.NotEqual(original, changed);
    }

    [Fact]
    public void ParentAreaChangesInvalidateHideoutVersion()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 10);
        var root = ComputeVersion(profile, CreateDefinitions(requiredCount: 2));
        var child = ComputeVersion(profile, CreateDefinitions(requiredCount: 2, parentAreaId: "parent"));

        Assert.NotEqual(root, child);
    }

    private static string ComputeVersion(
        QuestStatusProfileDto profile,
        IReadOnlyList<HideoutAreaDefinition> definitions)
    {
        return ProfileHideoutProgressSnapshotProvider.ComputeHideoutVersion(
            profile,
            definitions,
            new Dictionary<int, (int Level, bool IsConstructing)> { [1] = (1, false) },
            new Dictionary<string, int> { ["item"] = 2 },
            new Dictionary<string, int> { ["trader"] = 2 },
            new Dictionary<string, double> { ["trader"] = 0.2 },
            new Dictionary<string, int> { ["Strength"] = 100 });
    }

    private static IReadOnlyList<HideoutAreaDefinition> CreateDefinitions(
        int requiredCount,
        string? parentAreaId = null)
    {
        using var document = JsonDocument.Parse($$"""
            {
              "type": "Item",
              "templateId": "item",
              "count": {{requiredCount}}
            }
            """);
        var requirement = new HideoutRequirementRaw("Item", document.RootElement.Clone());
        var stage = new HideoutStageDefinition(2, [requirement]);
        return
        [
            new HideoutAreaDefinition(
                Type: 1,
                MaxLevel: 2,
                Stages: new Dictionary<int, HideoutStageDefinition> { [2] = stage },
                ParentAreaId: parentAreaId),
        ];
    }
}
