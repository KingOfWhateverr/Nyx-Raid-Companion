using NyxsQuestTracker.Server.Indexing.Rewards;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class PocketsRewardHandlerTests
{
    [Fact]
    public void CanHandleMatchesPocketsCaseInsensitively()
    {
        var handler = new PocketsRewardHandler();

        Assert.True(handler.CanHandle("Pockets"));
        Assert.True(handler.CanHandle("pockets"));
        Assert.False(handler.CanHandle("Item"));
    }

    [Fact]
    public void ResolveLabelUsesResolvedNameAndFallsBackWhenUnresolved()
    {
        Assert.Equal("Pockets 1x4 TUE", PocketsRewardHandler.ResolveLabel("65e080be269cbd5c5005e529", static _ => "Pockets 1x4 TUE"));
        Assert.Equal("Expanded Pockets", PocketsRewardHandler.ResolveLabel("65e080be269cbd5c5005e529", static _ => "Pockets"));
        Assert.Equal("Expanded Pockets", PocketsRewardHandler.ResolveLabel("65e080be269cbd5c5005e529", static tpl => tpl));
        Assert.Equal("Expanded Pockets", PocketsRewardHandler.ResolveLabel("65e080be269cbd5c5005e529", static _ => "   "));
        Assert.Equal("Expanded Pockets", PocketsRewardHandler.ResolveLabel(null, static tpl => tpl));
    }
}
