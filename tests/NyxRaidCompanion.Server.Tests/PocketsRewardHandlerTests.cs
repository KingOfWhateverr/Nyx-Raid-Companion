using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class PocketsRewardHandlerTests
{
    [Fact]
    public void ResolveLabelUsesResolvedNameAndFallsBackWhenUnresolved()
    {
        Assert.Equal("Pockets 1x4 TUE", TaskIndexRewardExtractor.ResolvePocketsLabel("65e080be269cbd5c5005e529", static _ => "Pockets 1x4 TUE"));
        Assert.Equal("Expanded Pockets", TaskIndexRewardExtractor.ResolvePocketsLabel("65e080be269cbd5c5005e529", static _ => "Pockets"));
        Assert.Equal("Expanded Pockets", TaskIndexRewardExtractor.ResolvePocketsLabel("65e080be269cbd5c5005e529", static tpl => tpl));
        Assert.Equal("Expanded Pockets", TaskIndexRewardExtractor.ResolvePocketsLabel("65e080be269cbd5c5005e529", static _ => "   "));
        Assert.Equal("Expanded Pockets", TaskIndexRewardExtractor.ResolvePocketsLabel(null, static tpl => tpl));
    }
}
