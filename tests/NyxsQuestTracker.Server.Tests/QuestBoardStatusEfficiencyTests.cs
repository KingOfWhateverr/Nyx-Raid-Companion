using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Status;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardStatusEfficiencyTests
{
    [Fact]
    public void StatusVersionIgnoresProfileStateThatCannotAffectTheProjection()
    {
        var keys = new QuestStatusVersionKeys(
            new HashSet<string>(["quest-a"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["condition-a"], StringComparer.OrdinalIgnoreCase));

        var baseline = ComputeStatusVersion(
            keys,
            new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = ["condition-a"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 1
            });

        var withIrrelevantState = ComputeStatusVersion(
            keys,
            new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started,
                ["quest-b"] = QuestStatus.Success
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = ["condition-a"],
                ["quest-b"] = ["condition-b"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 1,
                ["condition-b"] = 99
            });

        var withRelevantChange = ComputeStatusVersion(
            keys,
            new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = ["condition-a"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 2
            });

        Assert.Equal(baseline, withIrrelevantState);
        Assert.NotEqual(baseline, withRelevantChange);
    }

    private static string ComputeStatusVersion(
        QuestStatusVersionKeys keys,
        IReadOnlyDictionary<string, QuestStatus> questStatuses,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedConditions,
        IReadOnlyDictionary<string, int> counters)
        => ProfileQuestStatusSnapshotProvider.ComputeStatusVersion(
            keys,
            profileId: "profile",
            nickname: "PMC",
            side: "Usec",
            level: 10,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: questStatuses,
            completedByQuestId: completedConditions,
            taskConditionCounters: counters,
            indexVersion: "index");
}
