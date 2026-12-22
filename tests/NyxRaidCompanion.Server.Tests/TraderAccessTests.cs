using NyxRaidCompanion.Server.Status;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class TraderAccessTests
{
    [Fact]
    public void TraderAccessAndFixedDailyGroupsUseSptData()
    {
        const string id = "6916913beb80878779ec9b2b";
        var trader = CreateTrader(id, id, id);
        trader.Base.UnlockedByDefault = false;
        var provider = new ProfileTaskStatusSnapshotProvider(null!, null!, null!, null!, tradersTable: new TradersTable { [id] = trader });
        Assert.Equal(id, Assert.Single(provider.GetTraderIdsByDefaultAccess(false)));
        trader.Base.UnlockedByDefault = true;
        Assert.Empty(provider.GetTraderIdsByDefaultAccess(false));
        var group = new PmcDataRepeatableQuest
        {
            Name = "Daily_icebreaker",
            ActiveQuests = [Activator.CreateInstance<RepeatableQuest>()],
            InactiveQuests = [],
            ChangeRequirement = []
        };
        var daily = Assert.Single(RepeatableTaskConditionReader.EnumerateActiveTasks(new PmcData { RepeatableQuests = [group] }));
        Assert.Equal("daily", daily.Category);
        Assert.Same(group.ActiveQuests[0], daily.Task);
    }
}
