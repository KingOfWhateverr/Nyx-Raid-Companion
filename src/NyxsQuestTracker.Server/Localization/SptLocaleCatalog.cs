using System;
using System.Collections.Generic;
using System.IO;
using NyxsQuestTracker;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptLocaleCatalog
{
    private const string FallbackLanguage = "en";
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly LocaleService _localeService;

    private bool _loaded;
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private IReadOnlyDictionary<string, string> _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public SptLocaleCatalog(
        ISptLogger<NyxsQuestTrackerMod> logger,
        LocaleService localeService)
    {
        _logger = logger;
        _localeService = localeService;
    }

    public bool TryGetGlobalLocaleValue(string key, out string value)
    {
        EnsureLoaded();
        return _globalLocale.TryGetValue(key, out value!);
    }

    public bool TryGetEnglishGlobalLocaleValue(string key, out string value)
    {
        EnsureLoaded();
        return _globalLocale.TryGetValue(key, out value!);
    }

    public IReadOnlyDictionary<string, string> GetLoadedGlobalLocale()
    {
        EnsureLoaded();
        return _globalLocale;
    }

    public (string? DbRoot, string? FilePath, int EntryCount) GetGlobalLocaleDiagnostics()
    {
        EnsureLoaded();
        return (null, null, _globalLocale.Count);
    }

    public static IEnumerable<string> EnumerateDatabaseRoots()
    {
        var root = AppContext.BaseDirectory;

        yield return Path.Combine(root, "SPT_Data", "database");
        yield return Path.Combine(root, "Aki_Data", "Server", "database");
        yield return Path.Combine(root, "SPT_Data", "Server", "database");
        yield return Path.Combine(root, "database");
    }

    public void Refresh()
    {
        lock (_gate)
        {
            TryLoadSnapshotUnsafe();
        }
    }

    private void EnsureLoaded()
    {
        lock (_gate)
        {
            if (_loaded || (DateTime.UtcNow - _lastLoadAttemptUtc) < s_retryDelay)
            {
                return;
            }

            TryLoadSnapshotUnsafe();
        }
    }

    private void TryLoadSnapshotUnsafe()
    {
        _lastLoadAttemptUtc = DateTime.UtcNow;

        try
        {
            var snapshot = CopyLocaleDictionary(_localeService.GetLocaleDb(FallbackLanguage));
            if (snapshot.Count == 0)
            {
                return;
            }

            _globalLocale = snapshot;
            _loaded = true;
        }
        catch (Exception ex)
        {
            // Retain the previous good snapshot, if any. A first-load failure remains retryable.
            _logger.Error($"[QuestBoard] Failed to load injected global locale '{FallbackLanguage}': {ex}");
        }
    }

    internal static Dictionary<string, string> CopyLocaleDictionary(IReadOnlyDictionary<string, string>? source)
    {
        var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is null)
        {
            return copy;
        }

        foreach (var (key, value) in source)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                copy[key] = value;
            }
        }

        return copy;
    }
}
