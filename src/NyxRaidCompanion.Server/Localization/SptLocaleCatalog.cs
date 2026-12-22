using System;
using System.Collections.Generic;
using NyxRaidCompanion;
using NyxRaidCompanion.Core.Localization;
using NyxRaidCompanion.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;

namespace NyxRaidCompanion.Server.Localization;

// Publish the active locale and English fallback together so lookups see one generation.
// Throttle retries while SPT's locale data is unavailable at startup.
[Injectable(InjectionType.Singleton)]
public sealed class SptLocaleCatalog : IGlobalLocaleCatalog
{
    private const string FallbackLanguage = "en";
    private const long RetryDelayMilliseconds = 1000;

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly LocaleService _localeService;
    private readonly LocaleSettingsStore? _localeSettings;

    private sealed record Snapshot(string Code, IReadOnlyDictionary<string, string> English,
        IReadOnlyDictionary<string, string> Active, long Generation);
    private volatile Snapshot _snapshot = new(string.Empty, new Dictionary<string, string>(), new Dictionary<string, string>(), 0);
    public long LoadGeneration => _snapshot.Generation;
    private string _lastAttemptLocaleCode = string.Empty;
    private long _lastLoadAttemptMilliseconds;

    public SptLocaleCatalog(
        ISptLogger<NyxRaidCompanionMod> logger,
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
        return EnsureLoaded().Active.TryGetValue(key, out value!);
    }

    public bool TryGet(string key, out string value)
        => TryGetGlobalLocaleValue(key, out value);

    public bool TryGetEnglishGlobalLocaleValue(string key, out string value)
    {
        return EnsureLoaded().English.TryGetValue(key, out value!);
    }

    public void Refresh()
    {
        var targetLocale = ResolveConfiguredLocaleCode();
        lock (_gate)
        {
            TryLoadSnapshotUnsafe(targetLocale);
        }
    }

    public void Invalidate()
        => Refresh();

    private string ResolveConfiguredLocaleCode()
    {
        var configured = _localeSettings?.Get().LocaleCode;
        return string.IsNullOrWhiteSpace(configured)
            ? FallbackLanguage
            : configured.Trim();
    }

    private Snapshot EnsureLoaded()
    {
        var targetLocale = ResolveConfiguredLocaleCode();
        var snapshot = _snapshot;
        if (string.Equals(snapshot.Code, targetLocale, StringComparison.OrdinalIgnoreCase))
        {
            return snapshot;
        }

        lock (_gate)
        {
            if (!string.Equals(_snapshot.Code, targetLocale, StringComparison.OrdinalIgnoreCase)
                && (!string.Equals(_lastAttemptLocaleCode, targetLocale, StringComparison.OrdinalIgnoreCase)
                    || Environment.TickCount64 - _lastLoadAttemptMilliseconds >= RetryDelayMilliseconds))
            {
                TryLoadSnapshotUnsafe(targetLocale);
            }
            return _snapshot;
        }
    }

    private void TryLoadSnapshotUnsafe(string targetLocale)
    {
        _lastLoadAttemptMilliseconds = Environment.TickCount64;
        _lastAttemptLocaleCode = targetLocale;

        try
        {
            var english = CopyLocaleDictionary(_localeService.GetLocaleDb(FallbackLanguage));
            if (english.Count == 0)
            {
                return;
            }

            var active = new Dictionary<string, string>(english, StringComparer.OrdinalIgnoreCase);
            var loadedLocaleCode = targetLocale;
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
                    active = english;
                    loadedLocaleCode = FallbackLanguage;
                    _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed to load locale overlay '{targetLocale}', falling back to '{FallbackLanguage}': {ex.Message}");
                }
            }

            _snapshot = new Snapshot(loadedLocaleCode, english, active, _snapshot.Generation + 1);
        }
        catch (Exception ex)
        {
            // Retain the previous good snapshot, if any. A first-load failure remains retryable.
            _logger.Error($"{NyxRaidCompanionMod.LogPrefix} Failed to load injected global locale '{FallbackLanguage}': {ex}");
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
