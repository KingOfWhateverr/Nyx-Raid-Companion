using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Indexing;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskAcceptDelayTests
{
    [Fact]
    public void AcceptDelayScannerAndTreeResolverIgnoreZeroAvailableAfterWithPositiveDispersion()
    {
        // AvailableAfter = 0 with Dispersion = 7200 must emit (null, null).
        const string sourceTaskId = "693000000000000000000001";
        using var doc = JsonDocument.Parse(
            $$"""
              {
                "conditionType": "Quest",
                "target": "{{sourceTaskId}}",
                "status": [4],
                "availableAfter": 0,
                "dispersion": 7200
              }
              """);

        int? scanMin = null;
        int? scanMax = null;
        TaskConditionTreeScanner.ScanForAcceptDelayRanges(
            doc.RootElement,
            (min, max) =>
            {
                scanMin = min;
                scanMax = max;
            });
        Assert.Null(scanMin);
        Assert.Null(scanMax);

        var requirements = new[]
        {
            new TaskStartRequirementDto(
                Kind: "Task",
                TaskId: sourceTaskId,
                Statuses: [4],
                AvailableAfterSecondsMin: 0,
                AvailableAfterSecondsMax: 7200),
        };
        var (treeMin, treeMax) = TaskIndexTreeBuilder.ResolveAvailableAfterSecondsRange(requirements, sourceTaskId);
        Assert.Null(treeMin);
        Assert.Null(treeMax);
    }
}
