using System;
using System.IO;
using NyxRaidCompanion.DataAudit;
using Xunit;

namespace NyxRaidCompanion.Core.Tests;

public sealed class TaskAuditIntegrityTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;

    private void Write(string file, string json)
    {
        var path = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    [Fact]
    public void RecognizesCurrentTypesAndSeparatesHiddenAndLinkedStepsFromSideTasks()
    {
        Write("templates/mainQuests.json", """{"chapters":[{"ChapterId":"chapter"}]}""");
        Write("templates/quests.json", """
            {
              "side":{"conditions":{
                "AvailableForStart":[{"conditionType":"CompletableItem"},{"conditionType":"LocationTrigger"},
                  {"conditionType":"HasItem"},{"conditionType":"SearchAndDestroy"},{"conditionType":"PrestigeLevel"}],
                "AvailableForFinish":[{"id":"a","conditionType":"InZone","zoneIds":["sideZone"]},
                  {"id":"b","conditionType":"InZone","zoneIds":["mapped"]},
                  {"id":"c","conditionType":"InZone","zoneIds":["route"]}]},
                "localization":{"en":{"b":"Eliminate targets on Customs, Shoreline, or Woods","c":"Travel from Woods to Lighthouse"}},
                "rewards":{"Success":[{"type":"LocationUnlock"},{"type":"TraderDialogueUnlock"},{"type":"GlobalVariable"}]}},
              "step":{"conditions":{"AvailableForFinish":[{"id":"d","conditionType":"InZone","zoneIds":["stepZone"]}]}},
              "hidden":{"traderId":"67f7af56c117b6140af2a607","conditions":{"AvailableForFinish":[{"id":"e","conditionType":"InZone","zoneIds":["hiddenZone"]}]}},
              "chapter":{"isStoryQuest":true,"conditions":{"AvailableForFinish":[{"conditionType":"Quest","target":"step"}]}}
            }
            """);

        var report = TaskDatabaseAuditAnalyzer.Analyze(_root).Report;
        Assert.Empty(report.UnknownConditionTypes);
        Assert.Empty(report.UnknownRewardTypes);
        Assert.Equal(new TaskAuditResolutionDto(1, 2, 0, 0), report.SideTasks);
        Assert.Equal(new TaskAuditResolutionDto(3, 2, 0, 0), report.Storyline);
        Assert.DoesNotContain(report.UnresolvedZones, z => z.ZoneId == "mapped");
    }

    [Fact]
    public void ReportsBrokenReferencesIncompleteForksAndMissingBanners()
    {
        Write("templates/quests.json", """{"chapter":{},"valid":{}}""");
        Write("templates/mainQuests.json", """{"chapters":[{"ChapterId":"chapter"}]}""");
        Write("templates/dialogue.json", """
            {"elements":[{"Lines":[{"ConfirmationKey":"one_a"},{"ConfirmationKey":"one_b"},{"ConfirmationKey":"two_a"}]}]}
            """);
        Write("templates/variableGroups.json", """[{"id":"68e7f5b31005ee5e080a9809","variables":["x","x"]}]""");
        Write("storyline-advisories.json", """
            [{"chapterId":"chapter","stepIds":["valid","badStep"]},{"severity":"Warnn","category":"TpaeOrder","chapterId":"badChapter","stepId":"missingStep"},{"chapterId":"general","stepIds":[]}]
            """);
        Write("task-keys.json", """{"tasks":{"valid":[],"stale":[]}}""");
        Write("locations/lighthouse/base.json", """
            {"Id":"Lighthouse","BossLocationSpawn":[{"BossName":"exUsecFree","BossChance":100}],
             "Banners":[{"pic":{"path":"banners/missing.jpg"}}],"transits":[{"name":"LH_TRANSIT"}]}
            """);

        var audit = TaskDatabaseAuditAnalyzer.Analyze(_root, assetsPath: _root, checkBanners: true);
        Assert.Equal(1, audit.Report.IntegrityCounts["ConfirmationKey forks"]);
        Assert.Equal(1, audit.Report.IntegrityCounts["Lighthouse Rogues present"]);
        Assert.Equal(["lighthouse"], audit.LocationSignals.ExtractToMaps["LH_TRANSIT"]);
        var issues = string.Join(" ", audit.Report.IntegrityIssues);
        foreach (var token in new[] { "Warnn", "TpaeOrder", "badChapter", "badStep", "missingStep", "stale", "missing.jpg", "two", "repeated variable", "Prestige tiers" })
            Assert.Contains(token, issues, StringComparison.Ordinal);
        Assert.DoesNotContain("'valid'", issues, StringComparison.Ordinal);
        Assert.DoesNotContain("'general'", issues, StringComparison.Ordinal);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
