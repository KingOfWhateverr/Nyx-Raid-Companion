using System;
using System.Collections.Generic;
using System.IO;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using Xunit;

namespace NyxsQuestTracker.Core.Tests;

public sealed class QuestDatabaseAuditTests
{
    [Fact]
    public void MapLocaleTextMatcherMatchesUnambiguousSingleMapAndHonorsExclusions()
    {
        Assert.True(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Launch a yellow signal flare at the pier on Lighthouse",
            out var lighthouseMap));
        Assert.Equal("lighthouse", lighthouseMap);

        Assert.True(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Locate the ritual spot on Chekannaya st. on Streets of Tarkov",
            out var streetsMap));
        Assert.Equal("tarkovstreets", streetsMap);

        Assert.False(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Eliminate PMC operatives on any location (excluding Factory)",
            out _));

        Assert.False(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Obtain the folder in the laboratory on Customs",
            out var customsMapOnly) && customsMapOnly != "bigmap");
        Assert.True(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Obtain the folder in the laboratory on Customs",
            out var matchedCustoms));
        Assert.Equal("bigmap", matchedCustoms);

        Assert.False(MapLocaleTextMatcher.TryMatchSingleCanonicalMap(
            "Use the transit from Woods to Lighthouse",
            out _));
    }

    [Fact]
    public void AnalyzerHarvestsLocationSignalsAppliesOverridesReportsUnknownsAndSurvivesBoundsErrors()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nqt-audit-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dbRoot = Path.Combine(tempRoot, "database");
            Directory.CreateDirectory(Path.Combine(dbRoot, "locations", "bigmap"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "locations", "develop"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "templates"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "locales", "global"));

            File.WriteAllText(Path.Combine(dbRoot, "locations", "bigmap", "base.json"), """
                {
                  "exits": [
                    { "Name": "ZB-1011" },
                    { "Name": "Crossroads" }
                  ],
                  "BossLocationSpawn": [
                    { "BossName": "bossBully", "BossChance": 35, "BossEscortType": "followerBully", "BossEscortAmount": "4" },
                    { "BossName": "assault", "BossChance": 100 },
                    { "BossName": "gifter", "BossChance": 0 }
                  ]
                }
                """);

            File.WriteAllText(Path.Combine(dbRoot, "locations", "bigmap", "looseLoot.json"), """
                {
                  "spawnpointsForced": [
                    {
                      "template": {
                        "Items": [
                          { "_tpl": "tpl-quest-item" }
                        ]
                      }
                    }
                  ],
                  "spawnpoints": []
                }
                """);

            File.WriteAllText(Path.Combine(dbRoot, "locations", "develop", "base.json"), """
                {
                  "exits": [ { "Name": "DevExit" } ],
                  "BossLocationSpawn": [ { "BossName": "bossKnight", "BossChance": 100 } ]
                }
                """);

            File.WriteAllText(Path.Combine(dbRoot, "templates", "items.json"), """
                {
                  "tpl-quest-item": {
                    "_props": { "QuestItem": true }
                  }
                }
                """);

            File.WriteAllText(Path.Combine(dbRoot, "locales", "global", "en.json"), """
                {
                  "q-customs name": "Customs Check",
                  "q-any name": "Global Event Task"
                }
                """);

            File.WriteAllText(Path.Combine(dbRoot, "templates", "quests.json"), """
                {
                  "q-customs": {
                    "_id": "q-customs",
                    "QuestName": "Customs Check",
                    "location": "56f40101d2720b2a4d8b45d6",
                    "rewards": {
                      "Success": [
                        { "type": "Experience", "value": 1000 },
                        { "type": "FutureRewardType", "value": 1 }
                      ]
                    },
                    "conditions": {
                      "AvailableForFinish": [
                        {
                          "id": "c-visit",
                          "conditionType": "VisitPlace",
                          "target": "dorm_room_206"
                        },
                        {
                          "id": "c-item",
                          "conditionType": "FindItem",
                          "target": ["tpl-quest-item"],
                          "value": 1
                        },
                        {
                          "id": "c-future",
                          "conditionType": "FutureConditionType",
                          "value": 1
                        }
                      ]
                    }
                  },
                  "q-any": {
                    "_id": "q-any",
                    "QuestName": "Halloween Trial",
                    "type": "Event",
                    "location": "any",
                    "conditions": {
                      "AvailableForFinish": [
                        {
                          "id": "c-overridden",
                          "conditionType": "VisitPlace",
                          "target": "token_override_zone"
                        },
                        {
                          "id": "c-unresolved",
                          "conditionType": "InZone",
                          "zoneIds": ["mystery_zone_1"]
                        }
                      ]
                    }
                  },
                  "q-bad": {
                    "_id": "q-bad",
                    "QuestName": "Broken Quest",
                    "conditions": {
                      "AvailableForFinish": [
                        {
                          "conditionType": "FindItem",
                          "target": ["x"]
                        }
                      ]
                    }
                  }
                }
                """);

            var overrides = new QuestMapOverrideFileDto
            {
                Version = 1,
                TokenOverrides = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["token_override_zone"] = ["woods"]
                }
            };

            var result = QuestDatabaseAuditAnalyzer.Analyze(dbRoot, overrides);

            Assert.Equal(3, result.Report.QuestCount);
            Assert.Equal(1, result.Report.ConcreteMapCount);
            Assert.Equal(1, result.Report.OverrideEntryCount);
            Assert.Equal(["bigmap"], result.LocationSignals.ExtractToMaps["ZB-1011"]);
            Assert.Equal(["bigmap"], result.LocationSignals.BossRoleToMaps["bossBully"]);
            Assert.Equal(["bigmap"], result.LocationSignals.BossRoleToMaps["followerBully"]);
            Assert.False(result.LocationSignals.BossRoleToMaps.ContainsKey("assault"));
            Assert.False(result.LocationSignals.BossRoleToMaps.ContainsKey("gifter"));
            Assert.False(result.LocationSignals.ExtractToMaps.ContainsKey("DevExit"));
            Assert.Equal(["bigmap"], result.LocationSignals.QuestItemTplToMaps["tpl-quest-item"]);

            Assert.True(result.Report.UnknownConditionTypes.TryGetValue("FutureConditionType", out var unknownCondCount) && unknownCondCount > 0);
            Assert.Equal(1, result.Report.UnknownRewardTypes["FutureRewardType"]);
            Assert.Single(result.Report.ConditionDataErrors);
            Assert.Equal("q-bad", result.Report.ConditionDataErrors[0].QuestId);
            Assert.Single(result.Report.UnresolvedZones);
            Assert.Equal("mystery_zone_1", result.Report.UnresolvedZones[0].ZoneId);
            Assert.Single(result.Report.UnclassifiedEventCandidates);
            Assert.Equal("q-any", result.Report.UnclassifiedEventCandidates[0].QuestId);

            var markdown = QuestDatabaseAuditAnalyzer.FormatMarkdownReport(result.Report);
            Assert.Contains("FutureConditionType", markdown, StringComparison.Ordinal);
            Assert.Contains("FutureRewardType", markdown, StringComparison.Ordinal);
            Assert.Contains("mystery_zone_1", markdown, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
