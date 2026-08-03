using System;
using System.Collections.Generic;
using System.IO;
using NyxsQuestTracker.Server.IO;

using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class SptHideoutDatabasePathResolver
{
    private readonly object _gate = new();
    private string? _cachedDirectory;
    private IReadOnlyList<string> _cachedProbes = Array.Empty<string>();

    public string? FindHideoutDirectory(out IReadOnlyList<string> probedDirectories)
    {
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(_cachedDirectory) && Directory.Exists(_cachedDirectory))
            {
                probedDirectories = _cachedProbes;
                return _cachedDirectory;
            }

            var resolved = FindHideoutDirectoryCore(out probedDirectories);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                _cachedDirectory = resolved;
                _cachedProbes = probedDirectories;
            }

            return resolved;
        }
    }

    private static string? FindHideoutDirectoryCore(out IReadOnlyList<string> probedDirectories)
    {
        // Allow local dev runs to pin the SPT root instead of relying on directory walking.
        var sptRoot = Environment.GetEnvironmentVariable("NYX_SPT_ROOT");
        var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory, ModPathResolver.GetAssemblyDirectory() };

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

            foreach (var candidate in GetHideoutCandidates(serverRoot))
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
                foreach (var candidate in GetHideoutCandidates(dir.FullName))
                {
                    Probe(candidate);
                    if (Directory.Exists(candidate))
                    {
                        probedDirectories = probed;
                        return candidate;
                    }
                }

                foreach (var candidate in GetHideoutCandidates(Path.Combine(dir.FullName, "SPT")))
                {
                    Probe(candidate);
                    if (Directory.Exists(candidate))
                    {
                        probedDirectories = probed;
                        return candidate;
                    }
                }

                var direct = Path.Combine(dir.FullName, "database", "hideout");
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

    private static IEnumerable<string> GetHideoutCandidates(string root)
    {
        yield return Path.Combine(root, "SPT_Data", "database", "hideout");
        yield return Path.Combine(root, "SPT_Data", "Server", "database", "hideout");
        yield return Path.Combine(root, "database", "hideout");
    }
}
