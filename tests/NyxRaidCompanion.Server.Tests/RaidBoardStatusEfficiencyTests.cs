using System.Collections.Frozen;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardStatusEfficiencyTests
{
    [Fact]
    public void StatusVersionIgnoresProfileStateThatCannotAffectTheProjection()
    {
        var keys = new TaskStatusVersionKeys(
            new HashSet<string>(["task-a"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["condition-a"], StringComparer.OrdinalIgnoreCase));

        var baseline = ComputeStatusVersion(
            keys,
            new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = ["condition-a"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 1
            });

        var withIrrelevantState = ComputeStatusVersion(
            keys,
            new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started,
                ["task-b"] = TaskStatus.Success
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = ["condition-a"],
                ["task-b"] = ["condition-b"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 1,
                ["condition-b"] = 99
            });

        var withRelevantChange = ComputeStatusVersion(
            keys,
            new Dictionary<string, TaskStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = TaskStatus.Started
            },
            new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["task-a"] = ["condition-a"]
            },
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-a"] = 2
            });

        Assert.Equal(baseline, withIrrelevantState);
        Assert.NotEqual(baseline, withRelevantChange);
    }

    [Fact]
    public void AchievementCountersKeepFractionsAndExcludeUnrelatedTaskCounters()
    {
        var pmc = new
        {
            TaskConditionCounters = new Dictionary<string, object>
            {
                [" medal "] = new { Value = 1.75d },
                ["task"] = 5,
                ["negative"] = -2,
            },
        };
        var filter = new HashSet<string>(["MEDAL"], StringComparer.OrdinalIgnoreCase);
        var achievements = PmcProfileReader.ExtractTaskConditionCounters(pmc, filter);
        Assert.Equal(1.75d, Assert.Single(achievements).Value);
        var tasks = PmcProfileReader.ExtractTaskConditionCounters(pmc);
        Assert.Equal(1, tasks["medal"]);
        Assert.Equal(5, tasks["task"]);
        Assert.Equal(0, tasks["negative"]);
    }

    [Fact]
    public void InventoryConsumersShareOneReadOfEachStack()
    {
        var item = new CountingItem();
        var pmc = new { Inventory = new { Items = new[] { item }, Equipment = "gear" } };
        var resolved = new SelectedPmcProfileResult(("profile", pmc));
        var inventory = resolved.GetInventory();
        var tracked = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "key");
        var (_, equipped) = new PmcLoadoutSnapshotExtractor().ExtractWithEquippedIds(inventory, null);
        var counts = new ProfileInventoryCounter().CountRelevantItems(inventory, tracked, null, equipped);
        var keys = OwnedKeyStatusExtractor.Extract(inventory, tracked, null);
        var hideout = new FirInventoryCounter().CountStacksByTpl(resolved.GetInventory().Items, tracked);

        Assert.Same(inventory, resolved.ParsedInventory);
        Assert.Equal(3, Assert.Single(counts).Count);
        Assert.Equal(1, Assert.Single(keys).InPouchCount);
        Assert.Equal(3, hideout.FirByTpl["key"]);
        Assert.Equal(7, item.Reads);

        var ignored = new CountingItem();
        var filtered = new FirInventoryCounter().CountStacksByTpl([ignored], FrozenSet<string>.Empty);
        Assert.Empty(filtered.TotalByTpl);
        Assert.Equal(1, ignored.Reads);
    }

    private sealed class CountingItem
    {
        public int Reads { get; private set; }
        public string Id => Read("id");
        public string Template => Read("key");
        public string ParentId => Read("gear");
        public string SlotId => Read("SecuredContainer");
        public object Upd => Read(this);
        public int StackObjectsCount => Read(3);
        public bool SpawnedInSession => Read(true);

        private T Read<T>(T value)
        {
            Reads++;
            return value;
        }
    }

    private static string ComputeStatusVersion(
        TaskStatusVersionKeys keys,
        IReadOnlyDictionary<string, TaskStatus> taskStatuses,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedConditions,
        IReadOnlyDictionary<string, int> counters)
        => ProfileTaskStatusSnapshotProvider.ComputeStatusVersion(
            keys,
            profileId: "profile",
            nickname: "PMC",
            side: "Usec",
            level: 10,
            traderInfos: Array.Empty<TaskStatusTraderInfoDto>(),
            taskStatusById: taskStatuses,
            completedByTaskId: completedConditions,
            taskConditionCounters: counters,
            indexVersion: "index");
}
