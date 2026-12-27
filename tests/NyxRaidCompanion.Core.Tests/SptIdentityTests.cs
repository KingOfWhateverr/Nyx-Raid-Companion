using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Traders;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class SptIdentityTests
{
    [Theory]
    [InlineData("69af492a4819ea4ba10a69c5", "icebreaker")]
    [InlineData("65cc8f81a9aac3e77d0cfd3e", "terminal")]
    [InlineData("sandbox_start", "sandbox")]
    [InlineData("laboratory_dark", "laboratory")]
    public void ResolvesSptFiveLocations(string token, string expectedMapId)
        => Assert.Equal(expectedMapId, MapIdentityRegistry.TryResolveCanonicalId(token));

    [Fact]
    public void StoryOnlyContactsStayOutsideTraderRail()
    {
        Assert.True(TraderIdentityRegistry.IsStoryOnlyNpc(TraderIdentityRegistry.MrKerman));
        Assert.DoesNotContain(TraderIdentityRegistry.MrKerman, TraderIdentityRegistry.VanillaIdsInUiOrder);
        Assert.False(TraderIdentityRegistry.IsStoryOnlyNpc(TraderIdentityRegistry.Prapor));
        Assert.False(TraderIdentityRegistry.IsStoryOnlyNpc(null));
    }
}
