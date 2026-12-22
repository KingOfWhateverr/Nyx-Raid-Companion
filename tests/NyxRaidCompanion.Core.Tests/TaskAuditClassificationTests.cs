using NyxRaidCompanion.DataAudit;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class TaskAuditClassificationTests
{
    [Fact]
    public void TaskDatabaseAuditAnalyzerTreatsQuestAndStandingResetRewardsAsKnownAndCountsUnknownConditionsOnce()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"nrc-a-audit-{Guid.NewGuid():N}");
        try
        {
            var dbRoot = Path.Combine(tempRoot, "database");
            Directory.CreateDirectory(Path.Combine(dbRoot, "templates"));
            Directory.CreateDirectory(Path.Combine(dbRoot, "locales", "global"));

            File.WriteAllText(Path.Combine(dbRoot, "templates", "items.json"), "{}");
            File.WriteAllText(Path.Combine(dbRoot, "locales", "global", "en.json"), "{}");
            File.WriteAllText(Path.Combine(dbRoot, "templates", "quests.json"), """
                {
                  "q-audit-check": {
                    "_id": "q-audit-check",
                    "QuestName": "Audit Check",
                    "location": "56f40101d2720b2a4d8b45d6",
                    "rewards": {
                      "Started": [
                        { "type": "Quest", "target": "q-unlocked" }
                      ],
                      "Success": [
                        { "type": "TraderStandingReset", "target": "54cb50c76803fa8b248b4571", "value": 0.0 }
                      ]
                    },
                    "conditions": {
                      "AvailableForFinish": [
                        {
                          "id": "cond-unknown-root",
                          "conditionType": "UnknownRootCondition",
                          "value": 1
                        },
                        {
                          "id": "cond-counter",
                          "conditionType": "CounterCreator",
                          "value": 2,
                          "counter": {
                            "id": "counter-inner",
                            "conditions": [
                              {
                                "id": "cond-unknown-child",
                                "conditionType": "UnknownCounterChildCondition",
                                "value": 1
                              }
                            ]
                          }
                        }
                      ]
                    }
                  }
                }
                """);

            var result = TaskDatabaseAuditAnalyzer.Analyze(dbRoot);

            Assert.Empty(result.Report.UnknownRewardTypes);
            Assert.False(result.Report.UnknownRewardTypes.ContainsKey("Quest"));
            Assert.False(result.Report.UnknownRewardTypes.ContainsKey("TraderStandingReset"));

            Assert.Equal(2, result.Report.UnknownConditionTypes.Count);
            Assert.Equal(1, result.Report.UnknownConditionTypes["UnknownRootCondition"]);
            Assert.Equal(1, result.Report.UnknownConditionTypes["UnknownCounterChildCondition"]);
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
