using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Loads and caches trader name metadata used by trader display-name resolution.
/// This keeps trader-source ownership separate from locale catalog loading.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SptTraderCatalog
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    private bool _loaded;
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private int _loadAttemptCount;
    private IReadOnlyDictionary<string, string> _traderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public SptTraderCatalog(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public bool TryGetName(string traderId, out string traderName)
    {
        EnsureLoaded();
        return _traderNames.TryGetValue(traderId, out traderName!);
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (_loadAttemptCount > 0 && (now - _lastLoadAttemptUtc) < TimeSpan.FromSeconds(1))
        {
            return;
        }

        _lastLoadAttemptUtc = now;
        _loadAttemptCount++;

        try
        {
            _traderNames = LoadTraderNames();
        }
        catch (Exception ex)
        {
            _logger.Error($"[QuestBoard] Failed to load trader names: {ex}");
            _traderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        if (_traderNames.Count > 0)
        {
            _loaded = true;
        }
    }

    private static IReadOnlyDictionary<string, string> LoadTraderNames()
    {
        foreach (var dbRoot in SptLocaleCatalog.EnumerateDatabaseRoots())
        {
            var tradersDir = Path.Combine(dbRoot, "traders");
            if (!Directory.Exists(tradersDir))
            {
                continue;
            }

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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

                try
                {
                    using var fs = File.OpenRead(baseJson);
                    using var doc = JsonDocument.Parse(fs);

                    if (!doc.RootElement.TryGetProperty("nickname", out var nick) || nick.ValueKind != JsonValueKind.String)
                    {
                        if (doc.RootElement.TryGetProperty("base", out var b)
                            && b.ValueKind == JsonValueKind.Object
                            && b.TryGetProperty("nickname", out nick)
                            && nick.ValueKind == JsonValueKind.String)
                        {
                            // Resolved from nested base object.
                        }
                    }

                    var name = nick.ValueKind == JsonValueKind.String ? nick.GetString() : null;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                        {
                            name = n.GetString();
                        }
                        else if (doc.RootElement.TryGetProperty("base", out var b)
                                 && b.ValueKind == JsonValueKind.Object
                                 && b.TryGetProperty("name", out n)
                                 && n.ValueKind == JsonValueKind.String)
                        {
                            name = n.GetString();
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        dict[traderId] = name!;
                    }
                }
                catch
                {
                    // Ignore individual trader parse errors.
                }
            }

            return dict;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }
}
