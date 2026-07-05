using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Owns SPT global locale loading, caching, and load-state diagnostics.
/// This keeps raw locale ownership separate from domain-specific name resolution.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SptLocaleCatalog
{
    private const string FallbackLanguage = "en";

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly LocaleSettingsStore _localeSettings;

    private bool _loaded;
    private string _loadedLanguage = string.Empty;

    // The server can ask for locale text before the SPT DB is fully ready.
    // Do not permanently cache an empty load; allow later retries once the DB has initialized.
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private int _loadAttemptCount;
    private IReadOnlyDictionary<string, string> _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private string? _globalLocaleDbRoot;
    private string? _globalLocaleFilePath;
    private int _globalLocaleEntryCount;

    public SptLocaleCatalog(ISptLogger<NyxsQuestTrackerMod> logger, LocaleSettingsStore localeSettings)
    {
        _logger = logger;
        _localeSettings = localeSettings;
    }

    public bool TryGetGlobalLocaleValue(string key, out string value)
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
        return (_globalLocaleDbRoot, _globalLocaleFilePath, _globalLocaleEntryCount);
    }

    public static IEnumerable<string> EnumerateDatabaseRoots()
    {
        var root = AppContext.BaseDirectory;

        yield return Path.Combine(root, "SPT_Data", "database");
        yield return Path.Combine(root, "Aki_Data", "Server", "database");
        yield return Path.Combine(root, "SPT_Data", "Server", "database");
        yield return Path.Combine(root, "database");
    }

    private string GetSelectedLanguage()
    {
        try
        {
            var code = _localeSettings.Get().LocaleCode;
            if (!string.IsNullOrWhiteSpace(code))
            {
                return code.Trim();
            }
        }
        catch
        {
            // Ignore and fall back.
        }

        return FallbackLanguage;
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

        string? resolvedDbRoot = null;
        string? resolvedFilePath = null;
        var resolvedEntryCount = 0;

        try
        {
            var language = GetSelectedLanguage();

            if (!string.IsNullOrWhiteSpace(_loadedLanguage) && !string.Equals(_loadedLanguage, language, StringComparison.OrdinalIgnoreCase))
            {
                _loaded = false;
                _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            _globalLocale = LoadGlobalLocale(language, out resolvedDbRoot, out resolvedFilePath, out resolvedEntryCount);
        }
        catch (Exception ex)
        {
            _logger.Error($"[QuestBoard] Failed to load global locale '{GetSelectedLanguage()}': {ex}");
            _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            resolvedDbRoot = null;
            resolvedFilePath = null;
            resolvedEntryCount = 0;
        }

        _globalLocaleDbRoot = resolvedDbRoot;
        _globalLocaleFilePath = resolvedFilePath;
        _globalLocaleEntryCount = resolvedEntryCount;

        if (_globalLocaleEntryCount > 0)
        {
            _loadedLanguage = GetSelectedLanguage();
            _loaded = true;
        }
    }

    private static IReadOnlyDictionary<string, string> LoadGlobalLocale(string language, out string? resolvedDbRoot, out string? resolvedFilePath, out int entryCount)
    {
        resolvedDbRoot = null;
        resolvedFilePath = null;
        entryCount = 0;

        foreach (var dbRoot in EnumerateDatabaseRoots())
        {
            var file = Path.Combine(dbRoot, "locales", "global", $"{language}.json");
            if (!File.Exists(file))
            {
                continue;
            }

            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    dict[prop.Name] = prop.Value.GetString() ?? string.Empty;
                }
            }

            resolvedDbRoot = dbRoot;
            resolvedFilePath = file;
            entryCount = dict.Count;
            return dict;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }
}
