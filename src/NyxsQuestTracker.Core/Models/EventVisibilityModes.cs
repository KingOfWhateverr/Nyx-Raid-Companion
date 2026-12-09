using System;

namespace NyxsQuestTracker.Core.Models;

public static class EventVisibilityModes
{
    public const string Auto = "auto";
    public const string Show = "show";
    public const string Hide = "hide";

    public static string Normalize(string? mode, string fallback = Auto)
    {
        if (TryNormalize(mode, out var normalized))
        {
            return normalized;
        }

        return TryNormalize(fallback, out var normalizedFallback)
            ? normalizedFallback
            : Auto;
    }

    public static bool TryNormalize(string? mode, out string normalized)
    {
        if (string.IsNullOrWhiteSpace(mode))
        {
            normalized = string.Empty;
            return false;
        }

        switch (mode.Trim().ToLowerInvariant())
        {
            case Auto:
                normalized = Auto;
                return true;
            case Show:
                normalized = Show;
                return true;
            case Hide:
                normalized = Hide;
                return true;
            default:
                normalized = string.Empty;
                return false;
        }
    }

    public static string FromLegacyBool(bool enabled) => enabled ? Show : Hide;
}
