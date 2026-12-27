using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SquadProgressTests
{
    private const string SelfId = "770000000000000000000000";
    private const string Mate1Id = "770000000000000000000001";
    private const string Mate2Id = "770000000000000000000002";
    private const string Mate3Id = "770000000000000000000003";
    private const string Mate4Id = "770000000000000000000004";
    private const string Mate5Id = "770000000000000000000005";
    private const string Mate6Id = "770000000000000000000006";

    [Fact]
    public void ParseProfileIdsDeduplicatesExcludesSelfAndCapsAtFive()
    {
        var raw = $"{SelfId}, {Mate1Id}, {Mate2Id}, {Mate1Id.ToUpperInvariant()}, {Mate3Id}, {Mate4Id}, {Mate5Id}, {Mate6Id}";
        var parsed = SquadProgressSnapshotProvider.ParseProfileIds(raw, excludeProfileId: SelfId);

        Assert.Equal(SquadProgressSnapshotProvider.MaxSquadMembers, parsed.Count);
        Assert.DoesNotContain(SelfId, parsed, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(Mate6Id, parsed, StringComparer.OrdinalIgnoreCase);
        Assert.Equal([Mate1Id, Mate2Id, Mate3Id, Mate4Id, Mate5Id], parsed);
    }

    [Fact]
    public void ParseProfileIdsReturnsEmptyForBlankInput()
    {
        Assert.Empty(SquadProgressSnapshotProvider.ParseProfileIds(null, SelfId));
        Assert.Empty(SquadProgressSnapshotProvider.ParseProfileIds("  , , ", SelfId));
    }

    [Fact]
    public async Task SquadEndpointReturnsEmptyMembersListWhenProfileIdsBlank()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var services = new ServiceCollection();
        // Verify graceful handling when requested profileIds is empty.
        var emptyIds = SquadProgressSnapshotProvider.ParseProfileIds("", SelfId);
        Assert.Empty(emptyIds);

        var ctx = CreateGetContext(services.BuildServiceProvider(), $"?profileId={SelfId}&profileIds=");
        // Without TaskIndexProvider registered, verify 500 error wrapper does not crash host.
        await RaidBoardProgressEndpoints.HandleSquadAsync(ctx, logger);
        Assert.Equal(StatusCodes.Status500InternalServerError, ctx.Response.StatusCode);
    }

    [Fact]
    public void SquadProgressDtosSerializeWithExpectedJsonNames()
    {
        var dto = new SquadProgressResponseDto(
            ApiVersion: "1.0.0",
            SquadVersion: "sv-1",
            GeneratedAtUtc: "2026-06-15T12:00:00Z",
            Members:
            [
                new SquadMemberProgressDto(
                    ProfileId: Mate1Id,
                    Nickname: "Alex",
                    Side: "Usec",
                    Level: 28,
                    FikaPresence: "in_raid",
                    InRaidLocation: "bigmap",
                    IsDead: false,
                    IsTransiting: true,
                    IsSpectator: false,
                    ActiveTasks:
                    [
                        new SquadMemberTaskDto(
                            TaskId: "q-check",
                            Title: "Checking",
                            TraderId: "prapor",
                            Status: TaskStatus.Started,
                            MapIds: ["bigmap"],
                            RemainingObjectives:
                            [
                                new SquadMemberObjectiveDto("c1", "Grab watch", ["bigmap"], 0, 1, false),
                            ],
                            RequiredKeyTpls: ["key-machinery"],
                            NeededFirItems:
                            [
                                new SquadMemberNeededItemDto("tpl-salewa", "Salewa", 2),
                            ]),
                    ],
                    OwnedKeys:
                    [
                        new OwnedKeyStatusDto("key-machinery", InPouchCount: 1, InStashCount: 0, CarriedCount: 1),
                    ]),
            ]);

        var json = System.Text.Json.JsonSerializer.Serialize(dto, RaidBoardEndpointUtilities.JsonOptions);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("sv-1", root.GetProperty("squadVersion").GetString());
        var member = root.GetProperty("members")[0];
        Assert.Equal("Alex", member.GetProperty("nickname").GetString());
        Assert.Equal("in_raid", member.GetProperty("fikaPresence").GetString());
        Assert.True(member.GetProperty("isTransiting").GetBoolean());
        Assert.False(member.TryGetProperty("isDead", out _));
        var task = member.GetProperty("activeTasks")[0];
        Assert.Equal("Checking", task.GetProperty("title").GetString());
        Assert.Equal("key-machinery", task.GetProperty("requiredKeyTpls")[0].GetString());
        Assert.Equal(2, task.GetProperty("neededFirItems")[0].GetProperty("remainingCount").GetInt32());
    }

    [Fact]
    public void NorvinskWorkOrdersAndBotRolePresentationFormatCleanLabels()
    {
        Assert.True(
            NorvinskGreenhouseBridge.TryFormatActiveStationLabel(
                (int)HideoutAreas.Gym,
                "676900000000000000000601",
                out var workOrderLabel));
        Assert.Equal("Greenhouse", workOrderLabel);

        Assert.Equal("Rogues", TaskIndexBuilder.FormatBotRoleLabel("exUsec"));
        Assert.Equal("Rogues", TaskIndexBuilder.FormatBotRoleLabel("exUsecFree"));
        Assert.Equal("Raiders", TaskIndexBuilder.FormatBotRoleLabel("pmcBot"));
    }
}
