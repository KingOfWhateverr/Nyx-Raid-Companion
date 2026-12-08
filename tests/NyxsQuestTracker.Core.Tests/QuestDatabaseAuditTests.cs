using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using Xunit;

namespace NyxsQuestTracker.Core.Tests;

public sealed class QuestDatabaseAuditTests
{
    [Fact]
    public void MergerAppliesOverridesWithPrecedenceAndPrunesUnassigned()
    {
        var baseline = new QuestZoneCatalogFileDto
        {
            Version = 6,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase)
            {
                ["woods"] = new()
                {
                    ["zone"] = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["zone_alpha"] = new QuestZoneCatalogFileZoneDto
                        {
                            Quests = new(StringComparer.OrdinalIgnoreCase)
                            {
                                ["q1"] = new(StringComparer.OrdinalIgnoreCase)
                                {
                                    ["c1"] = new QuestZoneCatalogFileConditionOccurrenceDto { ConditionId = "c1" }
                                }
                            }
                        }
                    }
                }
            },
            UnassignedZones = new Dictionary<string, QuestZoneCatalogFileUnassignedZoneDto>(StringComparer.OrdinalIgnoreCase)
            {
                ["zone_alpha"] = new()
                {
                    Type = "zone",
                    Occurrences = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["q1:c1"] = new() { QuestId = "q1", ObjectiveId = "c1" }
                    }
                },
                ["zone_beta"] = new()
                {
                    Type = "visit",
                    Occurrences = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["q2:c2"] = new() { QuestId = "q2", ObjectiveId = "c2" }
                    }
                }
            }
        };

        var overrides = new QuestZoneCatalogFileDto
        {
            Version = 6,
            Maps = new Dictionary<string, QuestZoneCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase)
            {
                ["bigmap"] = new()
                {
                    ["zone"] = new(StringComparer.OrdinalIgnoreCase)
                    {
                        ["zone_alpha"] = new QuestZoneCatalogFileZoneDto(),
                        ["zone_beta"] = new QuestZoneCatalogFileZoneDto()
                    }
                }
            }
        };

        var merged = QuestZoneCatalogMerger.Merge(baseline, overrides);

        Assert.False(merged.Maps.ContainsKey("woods"));
        Assert.True(merged.Maps["bigmap"]["zone"].ContainsKey("zone_alpha"));
        Assert.True(merged.Maps["bigmap"]["zone"].ContainsKey("zone_beta"));
        Assert.False(merged.UnassignedZones.ContainsKey("zone_alpha"));
        Assert.False(merged.UnassignedZones.ContainsKey("zone_beta"));
    }

    [Fact]
    public void AnalyzerExtractsZonesReportsUnknownsAndSurvivesBoundsErrors()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "nqt-audit-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var dbRoot = Path.Combine(tempRoot, "database");
            Directory.CreateDirectory(Path.Combine(dbRoot, "locations", "bigmap"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "templates"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "locales", "global"));

            File.WriteAllText(Path.Combine(dbRoot, "locations", "bigmap", "base.json"), """
                {
                  "exits": [
                    { "Name": "ZB-1011" },
                    { "Name": "Crossroads" }
                  ],
                  "BossLocationSpawn": [
                    { "BossName": "bossBully", "BossEscortType": "followerBully" }
                  ]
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

            var result = QuestDatabaseAuditAnalyzer.Analyze(dbRoot);

            Assert.Equal(3, result.Report.QuestCount);
            Assert.Equal(1, result.Report.ConcreteMapCount);
            Assert.True(result.AutoDerivedCatalog.Maps["bigmap"]["extract"].ContainsKey("ZB-1011"));
            Assert.True(result.AutoDerivedCatalog.Maps["bigmap"]["bot"].ContainsKey("bossBully"));
            Assert.True(result.AutoDerivedCatalog.Maps["bigmap"]["visit"].ContainsKey("dorm_room_206"));
            Assert.True(result.AutoDerivedCatalog.Maps["bigmap"]["item"].ContainsKey("tpl-quest-item"));
            Assert.Equal(true, result.AutoDerivedCatalog.Maps["bigmap"]["item"]["tpl-quest-item"].QuestItem);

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
