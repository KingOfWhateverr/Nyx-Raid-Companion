using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class FikaCoopCompatibilityTests
{
    private const string HostId = "660000000000000000000001";
    private const string FriendId = "660000000000000000000002";
    private const string HeadlessId = "660000000000000000000003";

    private sealed class FakeLocationData
    {
        public string? Id { get; init; }
    }

    private sealed class FakeRaidConfig
    {
        public string? Location { get; init; }
    }

    private sealed class FakeFikaPlayer
    {
        public bool IsDead { get; init; }
        public bool IsTransiting { get; init; }
        public bool IsSpectator { get; init; }
    }

    private sealed class FakeFikaMatch
    {
        public FakeLocationData? LocationData { get; init; }
        public FakeRaidConfig? RaidConfig { get; init; }
        public string? Side { get; init; }
        public string? Status { get; init; }
        public bool IsHeadless { get; init; }
        public Dictionary<MongoId, FakeFikaPlayer> Players { get; init; } = new();
    }

    private static SptProfile CreateProfile(
        string id,
        string nickname,
        MemberCategory category = MemberCategory.Default)
        => new()
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(id),
                Edition = "edge_of_darkness",
            },
            CharacterData = new Characters
            {
                PmcData = new PmcData
                {
                    Info = new SptInfo
                    {
                        Nickname = nickname,
                        Side = "Usec",
                        Level = 24,
                        GameVersion = "edge_of_darkness",
                        MemberCategory = category,
                    },
                },
            },
        };

    [Fact]
    public void IsHeadlessProfileDetectsUnitTestMemberCategory()
    {
        var normal = CreateProfile(HostId, "Nyx");
        var headless = CreateProfile(HeadlessId, "headless_client", MemberCategory.UnitTest);

        Assert.False(LiveProfileSnapshotRetry.IsHeadlessProfile(normal));
        Assert.True(LiveProfileSnapshotRetry.IsHeadlessProfile(headless));
        Assert.False(LiveProfileSnapshotRetry.IsHeadlessProfile(null));
    }

    [Fact]
    public void LiveProfileSnapshotRetryRetriesOnceOnInvalidOperationException()
    {
        var attempts = 0;
        var result = LiveProfileSnapshotRetry.Run(() =>
        {
            attempts++;
            if (attempts == 1)
            {
                throw new InvalidOperationException("Collection was modified");
            }

            return 42;
        });

        Assert.Equal(2, attempts);
        Assert.Equal(42, result);
    }

    [Fact]
    public void FikaMatchBridgeProjectsTransitLocationScavSideSquadmatesAndExcludesHeadless()
    {
        var profiles = new Dictionary<MongoId, SptProfile>
        {
            [new MongoId(HostId)] = CreateProfile(HostId, "HostPlayer"),
            [new MongoId(FriendId)] = CreateProfile(FriendId, "Alex"),
            [new MongoId(HeadlessId)] = CreateProfile(HeadlessId, "headless_01", MemberCategory.UnitTest),
        };

        var match = new FakeFikaMatch
        {
            LocationData = new FakeLocationData { Id = "Woods" },
            RaidConfig = new FakeRaidConfig { Location = "bigmap" },
            Side = "Savage",
            Status = "IN_GAME",
            IsHeadless = true,
            Players = new Dictionary<MongoId, FakeFikaPlayer>
            {
                [new MongoId(HostId)] = new FakeFikaPlayer(),
                [new MongoId(FriendId)] = new FakeFikaPlayer { IsTransiting = true },
                [new MongoId(HeadlessId)] = new FakeFikaPlayer(),
            },
        };

        var projected = FikaMatchBridge.TryProjectMatch(match, HostId, profiles, out var state);

        Assert.True(projected);
        Assert.True(state.InRaid);
        Assert.Equal("Woods", state.Location);
        Assert.Equal("scav", state.Character);
        Assert.NotNull(state.FikaRaid);
        Assert.True(state.FikaRaid!.IsHeadless);
        Assert.Equal("in_game", state.FikaRaid.MatchStatus);
        var mate = Assert.Single(state.FikaRaid.Squadmates);
        Assert.Equal(FriendId, mate.ProfileId);
        Assert.Equal("Alex", mate.Nickname);
        Assert.True(mate.IsTransiting);
        Assert.False(mate.IsDead);
    }

    [Fact]
    public void FikaMatchBridgeMarksDeadOrSpectatingSelfAsNotInRaid()
    {
        var match = new FakeFikaMatch
        {
            LocationData = new FakeLocationData { Id = "bigmap" },
            Side = "Pmc",
            Status = "IN_GAME",
            Players = new Dictionary<MongoId, FakeFikaPlayer>
            {
                [new MongoId(HostId)] = new FakeFikaPlayer { IsDead = true },
                [new MongoId(FriendId)] = new FakeFikaPlayer(),
            },
        };

        var projected = FikaMatchBridge.TryProjectMatch(match, HostId, null, out var state);

        Assert.True(projected);
        Assert.False(state.InRaid);
        Assert.Null(state.Location);
        Assert.Null(state.FikaRaid);
    }

    [Fact]
    public void ActiveRaidStateResolverNormalizesMapBucketFromFikaMatchBridge()
    {
        var fika = new FikaMatchBridge(
            raidOverride: (pid, _) => string.Equals(pid, HostId, StringComparison.OrdinalIgnoreCase)
                ? new ActiveRaidState(
                    InRaid: true,
                    Location: "TarkovStreets",
                    Character: "pmc",
                    FikaRaid: new FikaRaidSquadDto(false, "in_game", [new FikaSquadmateDto(FriendId, "Alex")]))
                : null);

        var resolver = new ActiveRaidStateResolver(fikaMatchBridge: fika);
        var state = resolver.Resolve(HostId);

        Assert.True(state.InRaid);
        Assert.Equal("tarkovstreets", state.Location);
        Assert.Equal("pmc", state.Character);
        Assert.NotNull(state.FikaRaid);
        Assert.Single(state.FikaRaid!.Squadmates);

        var idleState = resolver.Resolve(FriendId);
        Assert.False(idleState.InRaid);
    }

    [Fact]
    public void TaskStatusVersionCacheRetainsMultipleConcurrentProfileIndexVersions()
    {
        var cache = new TaskStatusVersionCache();
        for (var i = 0; i < 6; i++)
        {
            var indexVersion = $"idx-player-{i}";
            var tree = new TaskTreeIndexResponseDto(
                "1.0.0",
                indexVersion,
                "2026-06-15T12:00:00Z",
                1,
                new TaskTreeIndexStatsDto(0, 0, 0, 0),
                []);
            cache.GetOrCreateProjection(tree);
        }

        // All 6 player index versions remain resident concurrently without thrashing.
        for (var i = 0; i < 6; i++)
        {
            var indexVersion = $"idx-player-{i}";
            var tree = new TaskTreeIndexResponseDto(
                "1.0.0",
                indexVersion,
                "2026-06-15T12:00:00Z",
                1,
                new TaskTreeIndexStatsDto(0, 0, 0, 0),
                []);
            var a = cache.GetOrCreateProjection(tree);
            var b = cache.GetOrCreateProjection(tree);
            Assert.Same(a, b);
        }
    }

    [Fact]
    public void FikaMatchBridgeResolvesScavCharacterIdsToCanonicalProfileIdsAndExcludesSelf()
    {
        const string HostScavId = "6600000000000000000000a1";
        const string FriendScavId = "6600000000000000000000a2";

        var hostProfile = CreateProfile(HostId, "HostPlayer");
        hostProfile.CharacterData!.ScavData = new PmcData { Id = new MongoId(HostScavId) };

        var friendProfile = CreateProfile(FriendId, "Alex");
        friendProfile.CharacterData!.ScavData = new PmcData { Id = new MongoId(FriendScavId) };

        var profiles = new Dictionary<MongoId, SptProfile>
        {
            [new MongoId(HostId)] = hostProfile,
            [new MongoId(FriendId)] = friendProfile,
        };

        var match = new FakeFikaMatch
        {
            LocationData = new FakeLocationData { Id = "Interchange" },
            Side = "Savage",
            Status = "IN_GAME",
            Players = new Dictionary<MongoId, FakeFikaPlayer>
            {
                [new MongoId(HostScavId)] = new FakeFikaPlayer(),
                [new MongoId(FriendScavId)] = new FakeFikaPlayer(),
            },
        };

        var projected = FikaMatchBridge.TryProjectMatch(match, HostId, profiles, out var state);

        Assert.True(projected);
        Assert.True(state.InRaid);
        Assert.Equal("scav", state.Character);
        Assert.NotNull(state.FikaRaid);
        var mate = Assert.Single(state.FikaRaid!.Squadmates);
        Assert.Equal(FriendId, mate.ProfileId);
        Assert.Equal("Alex", mate.Nickname);
    }

    [Fact]
    public async Task HostOnlyGuardAllowsLoopbackAndSameMachineLanIpWhileBlockingRemoteLanClientsWith403()
    {
        var loopbackV4 = new DefaultHttpContext();
        loopbackV4.Connection.RemoteIpAddress = IPAddress.Loopback;
        Assert.True(RaidBoardEndpointUtilities.IsLocalHostRequest(loopbackV4));

        var loopbackV6 = new DefaultHttpContext();
        loopbackV6.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;
        Assert.True(RaidBoardEndpointUtilities.IsLocalHostRequest(loopbackV6));

        var mappedV4 = new DefaultHttpContext();
        mappedV4.Connection.RemoteIpAddress = IPAddress.Loopback.MapToIPv6();
        Assert.True(RaidBoardEndpointUtilities.IsLocalHostRequest(mappedV4));

        var nullIp = new DefaultHttpContext();
        Assert.True(RaidBoardEndpointUtilities.IsLocalHostRequest(nullIp));

        // Fika host binding SPT backendIp to its own LAN/VPN IP opens browser on the same PC.
        var sameMachineLan = new DefaultHttpContext();
        sameMachineLan.Connection.LocalIpAddress = IPAddress.Parse("192.168.1.50");
        sameMachineLan.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        Assert.True(RaidBoardEndpointUtilities.IsLocalHostRequest(sameMachineLan));

        var wildcardLocal = new DefaultHttpContext();
        wildcardLocal.Connection.LocalIpAddress = IPAddress.Any;
        wildcardLocal.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
        Assert.False(RaidBoardEndpointUtilities.IsLocalHostRequest(wildcardLocal));

        var remoteContext = CreateJsonPostContext(new ServiceCollection().BuildServiceProvider(), "{}");
        remoteContext.Connection.LocalIpAddress = IPAddress.Parse("192.168.1.50");
        remoteContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.42");
        Assert.False(RaidBoardEndpointUtilities.IsLocalHostRequest(remoteContext));

        var blocked = await RaidBoardEndpointUtilities.WriteHostOnlyForbiddenIfRemoteAsync(remoteContext);
        Assert.True(blocked);
        Assert.Equal(StatusCodes.Status403Forbidden, remoteContext.Response.StatusCode);

        using var doc = ReadResponseJson(remoteContext);
        Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("host_only_setting", doc.RootElement.GetProperty("error").GetString());

        // POST /api/settings/profile must also block remote LAN/VPN callers with 403 host_only_setting.
        var remoteProfilePost = CreateJsonPostContext(
            new ServiceCollection().BuildServiceProvider(),
            $"{{\"profileId\":\"{HostId}\"}}");
        remoteProfilePost.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.42");
        await RaidBoardSettingsEndpoints.HandleProfilePostAsync(
            remoteProfilePost,
            TestLoggerFactory.Create<NyxRaidCompanionMod>());
        Assert.Equal(StatusCodes.Status403Forbidden, remoteProfilePost.Response.StatusCode);

        using var profilePostDoc = ReadResponseJson(remoteProfilePost);
        Assert.Equal("host_only_setting", profilePostDoc.RootElement.GetProperty("error").GetString());
    }
}
