using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;


/// <summary>
/// Discovers available global locale packs under the SPT database.
/// </summary>
[Injectable]
public sealed class SptGlobalLocaleDiscovery
{
    /// <summary>
    /// Discovers available global locale codes from the SPT locales folder.
    /// </summary>
    public IReadOnlyList<string> DiscoverGlobalLocaleCodes()
    {
        foreach (var dbRoot in EnumerateDatabaseRoots())
        {
            var globalDir = Path.Combine(dbRoot, "locales", "global");
            if (!Directory.Exists(globalDir))
            {
                continue;
            }

            try
            {
                var files = Directory.GetFiles(globalDir, "*.json", SearchOption.TopDirectoryOnly);
                var codes = files
                    .Select(Path.GetFileNameWithoutExtension)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return codes;
            }
            catch
            {
                // If discovery fails due to IO issues, keep probing other roots.
            }
        }

        return Array.Empty<string>();
    }

    private static IEnumerable<string> EnumerateDatabaseRoots()
    {
        // Keep in sync with SptDisplayNameResolver EnumerateDatabaseRoots.
        var root = AppContext.BaseDirectory;

        yield return Path.Combine(root, "SPT_Data", "database");
        yield return Path.Combine(root, "Aki_Data", "Server", "database");
        yield return Path.Combine(root, "SPT_Data", "Server", "database");
        yield return Path.Combine(root, "database");
    }
}
