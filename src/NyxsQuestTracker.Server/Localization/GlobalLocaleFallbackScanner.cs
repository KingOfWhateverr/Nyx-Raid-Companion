using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class GlobalLocaleFallbackScanner
{
    public string? FindFirstStringValue(string id, IReadOnlyList<string> suffixes)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmedId = id.Trim();
        foreach (var dbRoot in SptLocaleCatalog.EnumerateDatabaseRoots())
        {
            var globalDir = Path.Combine(dbRoot, "locales", "global");
            if (!Directory.Exists(globalDir))
            {
                continue;
            }

            foreach (var localeFile in Directory.EnumerateFiles(globalDir, "*.json"))
            {
                try
                {
                    using var fs = File.OpenRead(localeFile);
                    using var doc = JsonDocument.Parse(fs);
                    var root = doc.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    foreach (var suffix in suffixes)
                    {
                        var key = string.IsNullOrWhiteSpace(suffix) ? trimmedId : $"{trimmedId} {suffix}";
                        if (root.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.String)
                        {
                            var value = prop.GetString();
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                return value;
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore individual locale parse errors and continue searching.
                }
            }
        }

        return null;
    }
}
