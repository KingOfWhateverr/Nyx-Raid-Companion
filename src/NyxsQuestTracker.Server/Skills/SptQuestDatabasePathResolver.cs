using System;
using System.Collections.Generic;
using System.IO;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class SptQuestDatabasePathResolver
{
    private readonly object _gate = new();
    private string? _cachedPath;
    private IReadOnlyList<string> _cachedProbes = Array.Empty<string>();

    public string? FindQuestDatabasePath(out IReadOnlyList<string> probedPaths)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(_cachedPath) && File.Exists(_cachedPath))
            {
                probedPaths = _cachedProbes;
                return _cachedPath;
            }

            var resolved = FindQuestDatabasePathCore(out probedPaths);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                _cachedPath = resolved;
                _cachedProbes = probedPaths;
            }

            return resolved;
        }
    }

    private static string? FindQuestDatabasePathCore(out IReadOnlyList<string> probedPaths)
    {
        var sptRoot = Environment.GetEnvironmentVariable("NYX_SPT_ROOT");
        var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory, ModPathResolver.GetAssemblyDirectory() };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var probed = new List<string>(64);

        void Probe(string path)
        {
            if (seen.Add(path))
            {
                probed.Add(path);
            }
        }

        if (!string.IsNullOrWhiteSpace(sptRoot))
        {
            var root = sptRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var serverRoot = Directory.Exists(Path.Combine(root, "user", "mods")) ? root : Path.Combine(root, "SPT");
            foreach (var candidate in GetCandidates(serverRoot))
            {
                Probe(candidate);
                if (File.Exists(candidate))
                {
                    probedPaths = probed;
                    return candidate;
                }
            }
        }

        foreach (var start in starts)
        {
            var dir = new DirectoryInfo(start);
            for (var depth = 0; dir is not null && depth < 8; depth++, dir = dir.Parent)
            {
                foreach (var candidate in GetCandidates(dir.FullName))
                {
                    Probe(candidate);
                    if (File.Exists(candidate))
                    {
                        probedPaths = probed;
                        return candidate;
                    }
                }

                foreach (var candidate in GetCandidates(Path.Combine(dir.FullName, "SPT")))
                {
                    Probe(candidate);
                    if (File.Exists(candidate))
                    {
                        probedPaths = probed;
                        return candidate;
                    }
                }
            }
        }

        probedPaths = probed;
        return null;
    }

    private static IEnumerable<string> GetCandidates(string root)
    {
        yield return Path.Combine(root, "SPT_Data", "database", "templates", "quests.json");
        yield return Path.Combine(root, "SPT_Data", "Server", "database", "templates", "quests.json");
        yield return Path.Combine(root, "database", "templates", "quests.json");
    }
}
