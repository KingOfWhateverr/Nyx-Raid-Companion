using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class MapFixtures
{

    internal static LocationTable CreateLocationTable(
        Location? bigmap = null,
        Location? woods = null,
        Location? laboratory = null)
        => new()
        {
            Lighthouse2 = new Location(),
            SandboxStart = new Location(),
            Icebreaker = new Location(),
            Bigmap = bigmap ?? new Location(),
            Develop = new Location(),
            Factory4Day = new Location(),
            Factory4Night = new Location(),
            Interchange = new Location(),
            Laboratory = laboratory ?? new Location(),
            Lighthouse = new Location(),
            RezervBase = new Location(),
            Shoreline = new Location(),
            TarkovStreets = new Location(),
            Labyrinth = new Location(),
            Woods = woods ?? new Location(),
            Sandbox = new Location(),
            SandboxHigh = new Location(),
            Base = new LocationsBase { Paths = [] },
        };
}
