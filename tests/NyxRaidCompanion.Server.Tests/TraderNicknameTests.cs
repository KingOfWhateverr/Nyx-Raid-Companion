using NyxRaidCompanion.Server.Localization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TraderNicknameTests
{
    [Fact]
    public void TraderLocaleResolverFallsBackToTradersTableNicknameAndNameWhenLocaleMissing()
    {
        // TraderLocaleResolver falls back to TradersTable Base.Nickname, then Base.Name when locale key is absent.
        const string nickTraderId = "691000000000000000000001";
        const string nameTraderId = "691000000000000000000002";

        var (localeCatalog, _) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var traders = new TradersTable
        {
            [new MongoId(nickTraderId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(nickTraderId),
                    Nickname = "  Scorpion  ",
                    Name = "Ignored First Name",
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
            [new MongoId(nameTraderId)] = new Trader
            {
                Base = new TraderBase
                {
                    Id = new MongoId(nameTraderId),
                    Nickname = "   ",
                    Name = "  Ghost Broker  ",
                },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };

        var resolver = new TraderLocaleResolver(localeCatalog, traders);
        Assert.Equal("Scorpion", resolver.GetNickname(nickTraderId));
        Assert.Equal("Ghost Broker", resolver.GetNickname(nameTraderId));
    }
}
