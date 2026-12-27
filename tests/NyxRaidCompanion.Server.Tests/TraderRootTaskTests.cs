using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using Xunit;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TraderRootTaskTests
{
    [Fact]
    public void UnlockedLightkeeperNeedsAnExplicitQuestWhilePraporCanOfferRoots()
    {
        const string lightkeeper = "638f541a29ffd1183d187f57";
        const string prapor = "54cb50c76803fa8b248b4571";
        var pmc = new PmcData
        {
            Info = new Info { Nickname = "Fresh", Side = "Usec", Level = 1 },
            Quests = [],
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [new MongoId(lightkeeper)] = new TraderInfo { Unlocked = true },
                [new MongoId(prapor)] = new TraderInfo { Unlocked = true },
            },
        };
        static TaskTreeTraderDto TraderWithRoot(string traderId, string taskId) =>
            new(traderId, traderId, [new TaskBranchDto(taskId, taskId, null, traderId, 1, "Any",
                [], [], [], [], [], "unknown", null, null, [], [], [], [], [], [])]);

        var tree = new TaskTreeIndexResponseDto("1", "roots", "", 0, new(2, 2, 0, 0),
            [TraderWithRoot(lightkeeper, "keeper"), TraderWithRoot(prapor, "starter")]);
        var index = new TaskIndexProvider(new TaskIndexRuntimeState(), null!, null!);
        var provider = new ProfileTaskStatusSnapshotProvider(null!, index, new TaskStatusVersionCache(), new RaidBoardSnapshotCache());
        var prepared = provider.PrepareStatusSnapshot(new SelectedPmcProfileResult(("fresh", pmc)), tree);
        var status = provider.BuildStatusSnapshot(prepared);
        Assert.Contains(status.Traders, trader => trader.TraderId == lightkeeper && trader.Unlocked);
        var tasks = status.Tasks.ToDictionary(task => task.TaskId);
        Assert.Equal(TaskStatus.Locked, tasks["keeper"].Status);
        Assert.Equal(TaskStatus.AvailableForStart, tasks["starter"].Status);
    }
}
