using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Status.Lightkeeper;

/// <summary>
/// Locates Lightkeeper's trader directory and dialogue.json file in the SPT database.
/// <para>
/// SPT 4.x uses <c>SPT_Data</c> as the canonical data root (Aki_Data was discontinued).
/// Depending on where the server process is launched from, <see cref="AppContext.BaseDirectory"/>
/// may point at a nested "Server" folder. This locator probes the current directory, base directory,
/// and parent directories to find a valid <c>SPT_Data/database</c> root.
/// </para>
/// </summary>
internal static class SptLightkeeperDialogueLocator
{
    public static string? TryFindLightkeeperDialogueJsonPath(out IReadOnlyList<string> probedDatabaseRoots, out string? lightkeeperTraderId)
    {
        var dbRoots = BuildDatabaseRootCandidates();
        probedDatabaseRoots = dbRoots;

        lightkeeperTraderId = null;

        foreach (var dbRoot in dbRoots)
        {
            var tradersDir = Path.Combine(dbRoot, "traders");
            if (!Directory.Exists(tradersDir))
            {
                continue;
            }

            foreach (var dir in Directory.EnumerateDirectories(tradersDir))
            {
                var traderId = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(traderId))
                {
                    continue;
                }

                var baseJson = Path.Combine(dir, "base.json");
                if (!File.Exists(baseJson))
                {
                    continue;
                }

                if (!IsLightkeeperTraderBase(baseJson, traderId))
                {
                    continue;
                }

                // Found Lightkeeper trader id.
                lightkeeperTraderId = traderId;

                // Some DB layouts may include a per-trader dialogue.json.
                var traderDialogue = Path.Combine(dir, "dialogue.json");
                if (File.Exists(traderDialogue))
                {
                    return traderDialogue;
                }

                // SPT 4.x commonly stores dialogue in the templates folder.
                var templatesDialogue = Path.Combine(dbRoot, "templates", "dialogue.json");
                if (File.Exists(templatesDialogue))
                {
                    return templatesDialogue;
                }

                // If Lightkeeper is found but dialogue isn't present in this root, keep searching other roots.
                lightkeeperTraderId = null;
            }
        }

        return null;
    }

    private static bool IsLightkeeperTraderBase(string baseJsonPath, string traderId)
    {
        try
        {
            using var fs = File.OpenRead(baseJsonPath);
            using var doc = JsonDocument.Parse(fs);

            var root = doc.RootElement;

            string? nickname = null;

            if (TryGetString(root, "nickname", out var n))
            {
                nickname = n;
            }
            else if (root.TryGetProperty("base", out var b) && b.ValueKind == JsonValueKind.Object && TryGetString(b, "nickname", out n))
            {
                nickname = n;
            }

            if (!string.IsNullOrWhiteSpace(nickname))
            {
                var norm = NormalizeTraderName(nickname!, traderId);
                if (string.Equals(norm, "Lightkeeper", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            // Some databases may not provide nickname; fallback to directory id match for known Lightkeeper id shapes.
            // We avoid hard-coding a single id; just accept "caretaker"/"lightkeeper" in the id.
            if (traderId.Contains("caretaker", StringComparison.OrdinalIgnoreCase) || traderId.Contains("lightkeeper", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        catch
        {
            // ignore
        }

        return false;
    }

    private static bool TryGetString(JsonElement obj, string name, out string? value)
    {
        value = null;

        if (obj.ValueKind != JsonValueKind.Object)
            return false;

        if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
            return false;

        value = prop.GetString();
        return true;
    }

    private static string NormalizeTraderName(string resolvedName, string traderId)
    {
        // Mirror SptDisplayNameResolver overrides to keep matching consistent.
        if (string.IsNullOrWhiteSpace(resolvedName))
            return traderId;

        if (resolvedName.Equals("caretaker", StringComparison.OrdinalIgnoreCase))
            return "Lightkeeper";

        return resolvedName;
    }

    private static List<string> BuildDatabaseRootCandidates()
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var full = Path.GetFullPath(path.Trim());
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (full.Length == 0)
            {
                return;
            }

            if (seen.Add(full))
            {
                results.Add(full);
            }
        }

        foreach (var baseDir in EnumerateBaseDirectories())
        {
            Add(Path.Combine(baseDir, "SPT_Data", "database"));
            Add(Path.Combine(baseDir, "SPT_Data", "Server", "database"));

            // Also allow callers to provide SPT_Data directly (e.g., /root/spt/SPT_Data).
            Add(Path.Combine(baseDir, "database"));
        }

        return results;
    }

    private static IEnumerable<string> EnumerateBaseDirectories()
    {
        // BaseDirectory can be ".../Server" depending on host/runtime. CurrentDirectory is whatever launched the process.
        var seeds = new List<string>(2);

        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
        {
            seeds.Add(AppContext.BaseDirectory);
        }

        try
        {
            var cwd = Directory.GetCurrentDirectory();
            if (!string.IsNullOrWhiteSpace(cwd))
            {
                seeds.Add(cwd);
            }
        }
        catch
        {
            // ignore
        }

        foreach (var seed in seeds)
        {
            var current = seed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.IsNullOrWhiteSpace(current))
            {
                continue;
            }

            for (var i = 0; i < 5; i++)
            {
                yield return current;

                try
                {
                    var parent = Directory.GetParent(current)?.FullName;
                    if (string.IsNullOrWhiteSpace(parent) || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }

                    current = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (string.IsNullOrWhiteSpace(current))
                    {
                        break;
                    }
                }
                catch
                {
                    break;
                }
            }
        }
    }
}
