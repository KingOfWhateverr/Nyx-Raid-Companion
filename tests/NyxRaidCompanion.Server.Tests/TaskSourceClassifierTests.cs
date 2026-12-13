using NyxRaidCompanion.Core.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskSourceClassifierTests
{
    [Fact]
    public void ClassifiesVanillaVsModdedTasksByTraderAndIdShape()
    {
        var vanilla = TaskSourceClassifier.Classify("5967379186f77463860dadd6", "54cb50c76803fa8b248b4571");
        Assert.False(vanilla.IsModded);
        Assert.Equal("vanilla_heuristic", vanilla.Reason);

        var customTrader = TaskSourceClassifier.Classify("5967379186f77463860dadd6", "custom_mod_trader_01");
        Assert.True(customTrader.IsModded);
        Assert.Equal("custom_trader", customTrader.Reason);

        var nonMongoTask = TaskSourceClassifier.Classify("mod_task_alpha", "54cb50c76803fa8b248b4571");
        Assert.True(nonMongoTask.IsModded);
        Assert.Equal("non_standard_id", nonMongoTask.Reason);
    }
}
