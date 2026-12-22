using NyxRaidCompanion.Server.Maps;
using NyxRaidCompanion.Server.Tests.TestSupport;
using WTTServerCommonLib.Services;
using Xunit;

namespace WTTServerCommonLib.Services
{
    internal sealed class WTTCustomQuestZoneService(string mode) : IServiceProvider
    {
        private readonly object[] _zones = [new { ZoneId = "legacy", ZoneName = "Legacy zone", ZoneLocation = "woods" }];
        public bool Called { get; private set; }

        public object[]? GetZones()
        {
            Called = true;
            return mode switch
            {
                "legacy" => null,
                "throws" => throw new InvalidOperationException(),
                _ => [new { ZoneId = "modern", ZoneName = "Modern zone", ZoneLocation = "bigmap" }, new { ZoneId = "ignored", ZoneName = "Hidden", ZoneLocation = "develop" }]
            };
        }

        public object? GetService(Type type) => type == GetType() ? this : null;
    }
}

namespace NyxRaidCompanion.Server.Tests
{
    public sealed class WttZoneSignalTests
    {
        [Theory]
        [InlineData("modern", "Modern zone", "bigmap")]
        [InlineData("legacy", "Legacy zone", "woods")]
        [InlineData("throws", null, null)]
        public void OptionalZoneServiceUsesPublicApiThenLegacyFieldAndContainsExceptions(string mode, string? name, string? map)
        {
            var locations = MapFixtures.CreateLocationTable();
            var service = new WTTCustomQuestZoneService(mode);
            var zones = SptLocationMapSignalCatalog.BuildSnapshot(locations, _ => false, service).ZoneToMaps;
            Assert.True(service.Called);
            if (name is null) { Assert.Empty(zones); return; }
            Assert.Equal(2, zones.Count);
            Assert.Equal(map, Assert.Single(zones[mode]));
            Assert.Equal(map, Assert.Single(zones[name]));
            Assert.False(zones.ContainsKey("ignored"));
        }
    }
}
