using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class RaidBoardVersionsAndSha256Tests
{
    [Fact]
    public void RaidBoardVersionsExposeUnifiedApiVersionAndSchemas()
    {
        Assert.Equal("1.1.0", RaidBoardVersions.ApiVersion);
        Assert.Equal("1.1.0", RaidBoardVersions.IndexParserRevision);
        Assert.Equal(1, RaidBoardVersions.Schemas.Pins);
        Assert.Equal(1, RaidBoardVersions.Schemas.TaskVisibility);
        Assert.Equal(1, RaidBoardVersions.Schemas.Locale);
        Assert.Equal(1, RaidBoardVersions.Schemas.ProfileSelection);
        Assert.Equal(3, RaidBoardVersions.Schemas.EventTasksCatalog);
        Assert.Equal(1, RaidBoardVersions.Schemas.TaskMapOverrides);
        Assert.Equal(1, RaidBoardVersions.Schemas.TaskKeys);
        Assert.Equal(1, RaidBoardVersions.Schemas.TaskNotes);
    }

    [Fact]
    public void Wave1ACleanDtoContractsSerializeAndIgnoreRemovedShims()
    {
        // 1. TaskKeyFileDto no longer accepts legacy "quests" property.
        var legacyKeyJson = """{"version":1,"quests":{"q1":[{"tpl":"t1","mapId":"bigmap","room":"206"}]}}""";
        var parsedLegacyKeys = JsonSerializer.Deserialize<TaskKeyFileDto>(legacyKeyJson)!;
        Assert.Empty(parsedLegacyKeys.Tasks);

        var canonicalKeyJson = """{"version":1,"tasks":{"q1":[{"tpl":"t1","mapId":"bigmap","room":"206"}]}}""";
        var parsedCanonicalKeys = JsonSerializer.Deserialize<TaskKeyFileDto>(canonicalKeyJson)!;
        Assert.Single(parsedCanonicalKeys.Tasks);

        // 2. OwnedKeyStatusDto omits null/default Wave 1A fields and serializes non-defaults.
        var minimalKey = new OwnedKeyStatusDto("tpl-1", 1, 0, 0);
        var minimalKeyJson = JsonSerializer.Serialize(minimalKey);
        Assert.DoesNotContain("pouchRemainingUses", minimalKeyJson, StringComparison.Ordinal);
        Assert.DoesNotContain("carriedRemainingUses", minimalKeyJson, StringComparison.Ordinal);
        Assert.DoesNotContain("stashRemainingUses", minimalKeyJson, StringComparison.Ordinal);
        Assert.DoesNotContain("exhaustedCount", minimalKeyJson, StringComparison.Ordinal);

        var detailedKey = new OwnedKeyStatusDto("tpl-1", 1, 1, 1, 35, 40, 35, 20, 10, 2);
        var detailedKeyJson = JsonSerializer.Serialize(detailedKey);
        Assert.Contains("\"pouchRemainingUses\":35", detailedKeyJson, StringComparison.Ordinal);
        Assert.Contains("\"carriedRemainingUses\":20", detailedKeyJson, StringComparison.Ordinal);
        Assert.Contains("\"stashRemainingUses\":10", detailedKeyJson, StringComparison.Ordinal);
        Assert.Contains("\"exhaustedCount\":2", detailedKeyJson, StringComparison.Ordinal);

        // 3. RequiredItemInventoryStackDto omits default carriedCount and serializes non-zero carriedCount.
        var defaultStackJson = JsonSerializer.Serialize(new RequiredItemInventoryStackDto("tpl-2", 5, true));
        Assert.DoesNotContain("carriedCount", defaultStackJson, StringComparison.Ordinal);

        var carriedStackJson = JsonSerializer.Serialize(new RequiredItemInventoryStackDto("tpl-2", 5, true, CarriedCount: 3));
        Assert.Contains("\"carriedCount\":3", carriedStackJson, StringComparison.Ordinal);

        // 4. RaidBoardVersionsResponseDto includes settingsVersion.
        var versionsJson = JsonSerializer.Serialize(
            new RaidBoardVersionsResponseDto("1.1.0", "idx", "p1", "sv", "iv", "hv", "skv", "av", "set-v1"));
        Assert.Contains("\"settingsVersion\":\"set-v1\"", versionsJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Sha256HexMatchesStandardLowercaseVectors()
    {
        Assert.Equal(
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            Sha256Hex.Compute(string.Empty));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.Compute("abc"));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.Compute(Encoding.UTF8.GetBytes("abc")));
        Assert.Equal(
            "ba7816bf8f01cfea",
            Sha256Hex.ComputePrefix(Encoding.UTF8.GetBytes("abc"), 16));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.ComputePrefix(Encoding.UTF8.GetBytes("abc"), 128));
    }
}
