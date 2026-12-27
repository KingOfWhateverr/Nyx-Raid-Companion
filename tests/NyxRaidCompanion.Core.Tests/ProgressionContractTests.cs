using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class ProgressionContractTests
{
    [Fact]
    public void OptionalProgressionFieldsRoundTripAndOmitMissingValues()
    {
        var profile = new TaskStatusProfileDto("id", "name", "USEC", 42);
        var original = JsonSerializer.SerializeToElement(profile);
        Assert.False(original.TryGetProperty("leagueRank", out _));
        Assert.False(original.TryGetProperty("unlockedLocations", out _));

        var tier = new PrestigeTierSummaryDto(1, "tier", "Prestige 1", null, 2, [new("Item", "Kit")]);
        var json = JsonSerializer.SerializeToElement(profile with
        {
            Prestige = new(0, null, null, 6, [tier]),
            LeagueRank = 1,
            LeagueMaxRank = 3,
            LeagueRankName = "Rookie",
            UnlockedLocations = ["bigmap"]
        });
        var reward = json.GetProperty("prestige").GetProperty("allTiers")[0].GetProperty("rewards")[0];
        Assert.False(reward.TryGetProperty("amount", out _));
        Assert.Equal("Kit", reward.GetProperty("label").GetString());
        Assert.Equal(1, json.GetProperty("leagueRank").GetInt32());
        Assert.Equal(3, json.GetProperty("leagueMaxRank").GetInt32());
        Assert.Equal("Rookie", json.GetProperty("leagueRankName").GetString());
        Assert.Equal("bigmap", json.GetProperty("unlockedLocations")[0].GetString());
        Assert.Equal(tier.Title, json.Deserialize<TaskStatusProfileDto>()!.Prestige!.AllTiers![0].Title);
    }
}
