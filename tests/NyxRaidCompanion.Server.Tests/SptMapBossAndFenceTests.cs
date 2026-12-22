using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class SptMapBossAndFenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FenceMasterPoolIsExcludedWithoutLiveStock(bool hasFenceService)
    {
        const string fence = "579dc571d53a0658a154fbec";
        const string prapor = "54cb50c76803fa8b248b4571";
        const string item = "544fb45d4bdc2dee738b4568";
        var traders = new TradersTable
        {
            [new MongoId(fence)] = CreateTrader(fence, "600000000000000000000001", item),
            [new MongoId(prapor)] = CreateTrader(prapor, "600000000000000000000002", item),
        };

        FenceService? service = null;
        if (hasFenceService)
        {
            var config = new TraderConfig
            {
                Fence = null!,
                UpdateTime = [new UpdateTime { TraderId = new MongoId(fence), Seconds = new MinMax<int>(60, 60) }],
            };
            service = new FenceService(TestLoggerFactory.Create<FenceService>(), null!, traders,
                new TimeUtil(), new RandomUtil(TestLoggerFactory.Create<RandomUtil>(), null!),
                null!, null!, null!, null!, config, null!);
            service.SetFenceAssort(new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [] });
            service.SetFenceDiscountAssort(new TraderAssort { Items = [], BarterScheme = [], LoyalLevelItems = [] });
        }

        var catalog = new SptTraderAssortOfferCatalog(traders, static id => id, static id => id,
            logError: message => Assert.Fail(message), fenceService: service);

        Assert.Equal(prapor, Assert.Single(catalog.GetOffersByTemplateIds()[item]).TraderId);
    }

    [Theory]
    [InlineData(20, 60)]
    [InlineData(60, 20)]
    public void BossSpawnsUseCanonicalMapsAndDisplayNames(int sandboxChance, int sandboxHighChance)
    {
        var locations = new LocationTable
        {
            Lighthouse2 = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            Bigmap = CreateLocation("BigMap", "bossBully", 35),
            Factory4Day = new Location(),
            Factory4Night = CreateLocation("factory4_night", "sectantPriest", 10),
            Interchange = new Location(),
            Laboratory = new Location(),
            Lighthouse = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = new Location(),
            Sandbox = CreateLocation("sandbox", "bossKnight", sandboxChance),
            SandboxHigh = CreateLocation("sandbox_high", "bossKnight", sandboxHighChance),
            Base = new LocationsBase { Paths = [] },
        };

        var maps = new SptMapBossCatalog(locations).GetBossSpawnsByMap();

        Assert.Equal(3, maps.Count);
        Assert.Equal(new MapBossSpawnDto("bossBully", "Reshala", 35, false, null), Assert.Single(maps["bigmap"]));
        Assert.Equal(new MapBossSpawnDto("sectantPriest", "Cultists", 10, true, null),
            Assert.Single(maps["factory4_day"]));
        Assert.Equal(new MapBossSpawnDto("bossKnight", "The Goons", 60, false, null), Assert.Single(maps["sandbox"]));
    }
}
