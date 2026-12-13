using NyxRaidCompanion.Server.Localization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptTraderCatalogTests
{
    private const string NicknamedTraderId = "111111111111111111111111";
    private const string NamedTraderId = "222222222222222222222222";

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-mongo-id")]
    [InlineData("gggggggggggggggggggggggg")]
    public void CatalogRejectsMalformedTraderIdsWithoutThrowing(string traderId)
    {
        var catalog = new SptTraderCatalog([]);

        var found = catalog.TryGetName(traderId, out var traderName);

        Assert.False(found);
        Assert.Empty(traderName);
    }

    [Fact]
    public void CatalogObservesAddedTradersAndPrefersNicknameBeforeName()
    {
        var traders = new TradersTable();
        var catalog = new SptTraderCatalog(traders);

        Assert.False(catalog.TryGetName(NicknamedTraderId, out _));

        traders[new MongoId(NicknamedTraderId)] = CreateTrader(
            nickname: "The Nickname",
            name: "The Full Name");
        traders[new MongoId(NamedTraderId)] = CreateTrader(
            nickname: "   ",
            name: "Fallback Name");

        Assert.True(catalog.TryGetName(NicknamedTraderId, out var nickname));
        Assert.Equal("The Nickname", nickname);
        Assert.True(catalog.TryGetName(NamedTraderId, out var name));
        Assert.Equal("Fallback Name", name);
    }

    private static Trader CreateTrader(string nickname, string name)
        => new()
        {
            Assort = new TraderAssort(),
            Base = new TraderBase
            {
                Nickname = nickname,
                Name = name
            },
            Dialogue = [],
            QuestAssort = []
        };
}
