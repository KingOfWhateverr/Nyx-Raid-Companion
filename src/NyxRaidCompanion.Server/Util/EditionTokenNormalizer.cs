using System;

namespace NyxRaidCompanion.Server.Util;

internal static class EditionTokenNormalizer
{
    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var parts = raw.Trim()
            .Replace('-', '_')
            .Split([' ', '_'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }

        var token = string.Join('_', parts).ToLowerInvariant();
        return token is "unheard" or "the_unheard_edition"
            ? "unheard_edition"
            : token;
    }
}
