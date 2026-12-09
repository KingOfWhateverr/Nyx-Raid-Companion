using System;
using System.Collections.Generic;
using NyxsQuestTracker;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptLocaleCatalog : IGlobalLocaleCatalog
{
    private const string FallbackLanguage = "en";
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(1);

    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly LocaleService _localeService;
    private readonly LocaleSettingsStore? _localeSettings;

    private bool _loaded;
    private string _loadedLocaleCode = string.Empty;
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private IReadOnlyDictionary<string, string> _englishLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, string> _activeLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public SptLocaleCatalog(
        ISptLogger<NyxsQuestTrackerMod> logger,
        LocaleService localeService,
        LocaleSettingsStore? localeSettings = null)
    {
        _logger = logger;
        _localeService = localeService;
        _localeSettings = localeSettings;
    }

    public string ActiveLocaleCode => ResolveConfiguredLocaleCode();

    public bool TryGetGlobalLocaleValue(string key, out string value)
    {
        EnsureLoaded();
        return _activeLocale.TryGetValue(key, out value!);
    }

    public bool TryGet(string key, out string value)
        => TryGetGlobalLocaleValue(key, out value);

    public bool TryGetEnglishGlobalLocaleValue(string key, out string value)
    {
        EnsureLoaded();
        return _englishLocale.TryGetValue(key, out value!);
    }

    public IReadOnlyDictionary<string, string> GetLoadedGlobalLocale()
    {
        EnsureLoaded();
        return _activeLocale;
    }

    public (string? DbRoot, string? FilePath, int EntryCount) GetGlobalLocaleDiagnostics()
    {
        EnsureLoaded();
        return (null, null, _activeLocale.Count);
    }

    public void Refresh()
    {
        var targetLocale = ResolveConfiguredLocaleCode();
        lock (_gate)
        {
            TryLoadSnapshotUnsafe(targetLocale);
        }
    }

    private string ResolveConfiguredLocaleCode()
    {
        var configured = _localeSettings?.Get().LocaleCode;
        return string.IsNullOrWhiteSpace(configured)
            ? FallbackLanguage
            : configured.Trim();
    }

    private void EnsureLoaded()
    {
        var targetLocale = ResolveConfiguredLocaleCode();
        lock (_gate)
        {
            var localeChanged = _loaded
                && !string.Equals(_loadedLocaleCode, targetLocale, StringComparison.OrdinalIgnoreCase);
            if (_loaded && !localeChanged)
            {
                return;
            }

            if (!_loaded && (DateTime.UtcNow - _lastLoadAttemptUtc) < s_retryDelay)
            {
                return;
            }

            TryLoadSnapshotUnsafe(targetLocale);
        }
    }

    private void TryLoadSnapshotUnsafe(string targetLocale)
    {
        _lastLoadAttemptUtc = DateTime.UtcNow;

        try
        {
            var english = CopyLocaleDictionary(_localeService.GetLocaleDb(FallbackLanguage));
            if (english.Count == 0)
            {
                return;
            }

            var active = new Dictionary<string, string>(english, StringComparer.OrdinalIgnoreCase);
            if (!string.Equals(targetLocale, FallbackLanguage, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var overlay = _localeService.GetLocaleDb(targetLocale);
                    if (overlay is not null)
                    {
                        foreach (var (key, value) in overlay)
                        {
                            if (!string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(value))
                            {
                                active[key] = value;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warning($"[QuestBoard] Failed to load locale overlay '{targetLocale}', falling back to '{FallbackLanguage}': {ex.Message}");
                }
            }

            _englishLocale = english;
            _activeLocale = active;
            _loadedLocaleCode = targetLocale;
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
