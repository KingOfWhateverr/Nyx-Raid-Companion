using System.Text.Json;
using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ArenaFailRuleTests
{
    [Fact]
    public void TaskFailRuleExtractorPreservesOuterCounterThresholdAlongsideChildArenaMatchPlaceValue()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "fail-to-great-heights-p4",
              "conditionType": "CounterCreator",
              "value": 4,
              "counter": {
                "id": "fail-counter",
                "conditions": [
                  {
                    "id": "fail-arena-mode",
                    "conditionType": "ArenaGameMode",
                    "target": ["TeamFight", "BlastGang"]
                  },
                  {
                    "id": "fail-arena-place",
                    "conditionType": "ArenaMatchPlace",
                    "compareMethod": ">",
                    "value": 1
                  }
                ]
              }
            }
            """);

        var extractor = new TaskFailRuleExtractor();
        var rule = Assert.Single(extractor.Extract([doc.RootElement]));

        Assert.Equal("ArenaPlacement", rule.TriggerKind);
        Assert.Equal(">", rule.CompareMethod);
        Assert.Equal(1d, rule.Value);
        Assert.Equal(4, rule.CounterThreshold);
    }
}
