using System;
using System.Collections.Generic;
using System.IO;

using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Best-effort resolver for on-disk SPT database paths.
/// </summary>
[Injectable]
public sealed class SptDatabasePathResolver : ISptDatabasePathResolver
{
    /// <inheritdoc />
    public string? FindLocationsDirectory(out IReadOnlyList<string> probedDirectories)
    {
        var sptRoot = Environment.GetEnvironmentVariable("NYX_SPT_ROOT");
        var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };

        var probed = new List<string>(capacity: 64);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Probe(string candidate)
        {
            if (seen.Add(candidate))
            {
                probed.Add(candidate);
            }
        }

        if (!string.IsNullOrWhiteSpace(sptRoot))
        {
            var root = sptRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var serverRoot = Directory.Exists(Path.Combine(root, "user", "mods"))
                ? root
                : Path.Combine(root, "SPT");

            foreach (var candidate in GetLocationsCandidates(serverRoot))
            {
                Probe(candidate);
                if (Directory.Exists(candidate))
                {
                    probedDirectories = probed;
                    return candidate;
                }
            }
        }

        foreach (var start in starts)
        {
            var dir = new DirectoryInfo(start);
            for (var depth = 0; dir is not null && depth < 8; depth++, dir = dir.Parent)
            {
                foreach (var candidate in GetLocationsCandidates(dir.FullName))
                {
                    Probe(candidate);
                    if (Directory.Exists(candidate))
                    {
                        probedDirectories = probed;
                        return candidate;
                    }
                }

                foreach (var candidate in GetLocationsCandidates(Path.Combine(dir.FullName, "SPT")))
                {
                    Probe(candidate);
                    if (Directory.Exists(candidate))
                    {
                        probedDirectories = probed;
                        return candidate;
                    }
                }

                var direct = Path.Combine(dir.FullName, "database", "locations");
                Probe(direct);
                if (Directory.Exists(direct) && dir.Name.Equals("Server", StringComparison.OrdinalIgnoreCase))
                {
                    probedDirectories = probed;
                    return direct;
                }
            }
        }

        probedDirectories = probed;
        return null;
    }

    private static IEnumerable<string> GetLocationsCandidates(string root)
    {
        yield return Path.Combine(root, "SPT_Data", "database", "locations");
        yield return Path.Combine(root, "Aki_Data", "Server", "database", "locations");
        yield return Path.Combine(root, "SPT_Data", "Server", "database", "locations");
        yield return Path.Combine(root, "database", "locations");
    }
}
