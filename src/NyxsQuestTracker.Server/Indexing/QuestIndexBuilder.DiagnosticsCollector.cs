using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server;
using NyxsQuestTracker.Server.Diagnostics;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestIndexDiagnosticsCollector
{
    public Dictionary<string, int> UnknownConditionTypes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> BuildErrors { get; } = new(64);

    public List<string> EventGraphWarnings { get; } = new(16);

    public ConditionDiagnosticsCollector ConditionDiagnostics { get; } = new();

    public List<MinLevelAnomalyDto> MinLevelAnomalies { get; } = new(16);

    public void Log(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        if (BuildErrors.Count > 0)
        {
            var top = string.Join(" | ", BuildErrors.Take(8));
            logger.Error($"[Nyx''s Quest Tracker] Quest index build encountered {BuildErrors.Count} error(s). Top: {top}");
        }

        if (UnknownConditionTypes.Count > 0)
        {
            var unknownTop = string.Join(", ", UnknownConditionTypes
                .OrderByDescending(kv => kv.Value)
                .Take(10)
                .Select(kv => $"{kv.Key}={kv.Value}"));
            logger.Warning($"[Nyx''s Quest Tracker] Unknown condition types observed (count={UnknownConditionTypes.Count}). Top: {unknownTop}");
        }

        if (EventGraphWarnings.Count > 0)
        {
            var top = string.Join(" | ", EventGraphWarnings.Take(8));
            logger.Warning($"[Nyx''s Quest Tracker] Event-chain graph skipped {EventGraphWarnings.Count} malformed condition root(s). Top: {top}");
        }
    }
}
