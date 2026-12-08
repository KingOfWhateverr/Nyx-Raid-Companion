using NyxsQuestTracker.Core.Indexing;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestSourceClassifierTests
{
    [Fact]
    public void ClassifiesVanillaVsModdedQuestsByTraderAndIdShape()
    {
        var vanilla = QuestSourceClassifier.Classify("5967379186f77463860dadd6", "54cb50c76803fa8b248b4571");
        Assert.False(vanilla.IsModded);
        Assert.Equal("vanilla_heuristic", vanilla.Reason);

        var customTrader = QuestSourceClassifier.Classify("5967379186f77463860dadd6", "custom_mod_trader_01");
        Assert.True(customTrader.IsModded);
        Assert.Equal("custom_trader", customTrader.Reason);

        var nonMongoQuest = QuestSourceClassifier.Classify("mod_quest_alpha", "54cb50c76803fa8b248b4571");
        Assert.True(nonMongoQuest.IsModded);
        Assert.Equal("non_standard_id", nonMongoQuest.Reason);
    }
}
