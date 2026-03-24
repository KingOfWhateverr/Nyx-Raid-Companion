using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker;
using NyxsQuestTracker.Core.Localization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Best-effort display-name resolver for quests, items, traders, and related unlock labels.
/// Fallback order is intentionally tolerant because SPT locale data is not perfectly uniform:
/// loaded locale -> alternate key shapes -> broader locale scan -> raw id/tpl.
/// </summary>
[Injectable]
public sealed class SptDisplayNameResolver
{
    private const string FallbackLanguage = "en";

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    private readonly LocaleSettingsStore _localeSettings;

    private bool _loaded;
    private string _loadedLanguage = string.Empty;

    // The server can ask for names before the SPT DB is fully ready.
    // Do not permanently cache an empty load; allow later retries once the DB has initialized.
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private int _loadAttemptCount;
    private IReadOnlyDictionary<string, string> _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyDictionary<string, (string? Name, string? ShortName, string? InternalName, bool QuestItem)> _itemTemplates =
        new Dictionary<string, (string?, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, string> _customizationNameCache = new(StringComparer.OrdinalIgnoreCase);

    // Debug/diagnostics: where the locale was loaded from.
    private string? _globalLocaleDbRoot;
    private string? _globalLocaleFilePath;
    private int _globalLocaleEntryCount;
    /// <summary>
    /// Resolves quest and condition display strings from SPT global locale files (e.g. locales/global/en.json).
    /// 
    /// Quest keys typically use the pattern: &lt;questId&gt; name/description.
    /// Condition keys are usually the raw condition node id (optionally with suffixes like " description").
    /// </summary>
    /// <param name="logger">SPT logger.</param>
    /// <param name="localeSettings">Locale preference store used to choose the active global locale.</param>
    public SptDisplayNameResolver(ISptLogger<NyxsQuestTrackerMod> logger, LocaleSettingsStore localeSettings)
    {
        _logger = logger;
        _localeSettings = localeSettings;
    }

    /// <summary>
    /// Try to resolve a raw global-locale key.
    /// </summary>
    public bool TryGetGlobalLocaleValue(string key, out string value)
    {
        EnsureLoaded();
        return _globalLocale.TryGetValue(key, out value!);
    }

    /// <summary>
    /// Resolve an item display label; defaults to the item's ShortName when available.
    /// Falls back to Name and then to template metadata before returning <paramref name="itemTpl"/>.
    /// </summary>
    public string ItemShortNameOrTpl(string itemTpl)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(itemTpl))
            return itemTpl;

        var tpl = itemTpl.Trim();

        // Preferred item label precedence for compact UI surfaces.
        if (_globalLocale.TryGetValue($"{tpl} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
            return shortName;

        if (_globalLocale.TryGetValue($"{tpl} Name", out var name) && !string.IsNullOrWhiteSpace(name))
            return name;

        // Fallback to template metadata.
        if (_itemTemplates.TryGetValue(tpl, out var meta))
        {
            if (!string.IsNullOrWhiteSpace(meta.ShortName))
                return meta.ShortName;
            if (!string.IsNullOrWhiteSpace(meta.Name))
                return meta.Name;
            if (!string.IsNullOrWhiteSpace(meta.InternalName))
                return meta.InternalName;
        }

        return tpl;
    }

    /// <summary>
    /// Resolve an item display label; defaults to the item's long-form Name when available.
    /// Falls back to ShortName and then to template metadata before returning <paramref name="itemTpl"/>.
    /// </summary>
    public string ItemNameOrTpl(string itemTpl)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(itemTpl))
            return itemTpl;

        var tpl = itemTpl.Trim();

        // Preferred item label precedence for long-form item names.
        if (_globalLocale.TryGetValue($"{tpl} Name", out var name) && !string.IsNullOrWhiteSpace(name))
            return name;

        if (_globalLocale.TryGetValue($"{tpl} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
            return shortName;

        // Fallback to template metadata.
        if (_itemTemplates.TryGetValue(tpl, out var meta))
        {
            if (!string.IsNullOrWhiteSpace(meta.Name))
                return meta.Name;
            if (!string.IsNullOrWhiteSpace(meta.ShortName))
                return meta.ShortName;
            if (!string.IsNullOrWhiteSpace(meta.InternalName))
                return meta.InternalName;
        }

        return tpl;
    }

    /// <summary>
    /// Returns true when the given item template is marked as a quest item in the item templates DB.
    /// </summary>
    public bool IsQuestItemTpl(string? itemTpl)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(itemTpl))
        {
            return false;
        }

        var tpl = itemTpl.Trim();
        if (tpl.Length == 0)
        {
            return false;
        }

        return _itemTemplates.TryGetValue(tpl, out var meta) && meta.QuestItem;
    }


    /// <summary>
    /// Resolve a trader display label from trader database files.
    /// Falls back to <paramref name="traderId"/> when unresolved.
    /// </summary>
    public string TraderNameOrId(string traderId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(traderId))
        {
            return traderId;
        }

        var id = traderId.Trim();
        var names = LoadTraderNames();
        return names.TryGetValue(id, out var name) && !string.IsNullOrWhiteSpace(name) ? name : id;
    }

    /// <summary>
    /// Resolve a customization/clothing display label from the global locale.
    /// Falls back to <paramref name="customizationId"/> when unresolved.
    /// </summary>
    public string CustomizationNameOrId(string customizationId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(customizationId))
        {
            return customizationId;
        }

        var id = customizationId.Trim();

        if (_customizationNameCache.TryGetValue(id, out var cached) && !string.IsNullOrWhiteSpace(cached))
        {
            return cached;
        }

        // Clothing/customization keys are inconsistent across locale dumps, so widen the search
        // before falling back to the raw customization id.
        var resolved = ResolveCustomizationNameFromLoadedLocale(id)
            ?? ResolveCustomizationNameFromAnyGlobalLocaleFile(id)
            ?? id;

        _customizationNameCache[id] = resolved;
        return resolved;
    }

    /// <summary>
    /// Resolve an achievement display label from the global locale.
    /// Falls back to <paramref name="achievementId"/> when unresolved.
    /// </summary>
    public string AchievementNameOrId(string achievementId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(achievementId))
        {
            return achievementId;
        }

        var id = achievementId.Trim();
        var resolved = ResolveAchievementNameFromLoadedLocale(id)
            ?? ResolveAchievementNameFromAnyGlobalLocaleFile(id)
            ?? id;

        return resolved;
    }
    /// <summary>
    /// Resolve a quest display name from a locale key or raw name; falls back to <paramref name="questId"/> when unresolved.
    /// </summary>
    public string QuestNameOrId(string questId, string? nameOrLocaleKey)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(questId))
            return questId;

        if (string.IsNullOrWhiteSpace(nameOrLocaleKey))
            return questId;

        var candidate = nameOrLocaleKey.Trim();

        // Exact lookup first (candidate is often "<questId> name")
        if (_globalLocale.TryGetValue(candidate, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
            return resolved;

        // Common patterns from SPT quest schema: "<id> name", "<id> title", etc. :contentReference[oaicite:2]{index=2}
        // Locale resolution notes:
        // - Quest strings are usually keyed as "<questId> name/description/...".
        // - Condition/objective strings are usually keyed by the condition node id itself (sometimes with " description/name/title" suffixes).
        // - For composite conditions (e.g. CounterCreator), the leaf condition id frequently has no locale entry; the root condition id often owns the human-readable text.
        var keysToTry = new[]
                {
            $"{questId} name",
            $"{questId} title",
            $"{candidate} name",
            $"{candidate} title"
        };

        foreach (var k in keysToTry)
        {
            if (_globalLocale.TryGetValue(k, out resolved) && !string.IsNullOrWhiteSpace(resolved))
                return resolved;
        }

        // Only treat candidate as human text if it does NOT look like a locale key.
        if (!LooksLikeLocaleKey(candidate) && candidate.Contains(' ') && candidate.Length >= 3)
            return candidate;

        return questId;
    }

    /// <summary>
    /// Resolve best-effort human-readable objective text for a quest condition.
    ///
    /// Objective strings are keyed directly by the condition ID in the locale file.
    /// Returns null when the condition ID does not resolve.
    /// </summary>
    public string? ObjectiveTextOrNull(string questId, string? conditionId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(conditionId))
            return null;

        var id = conditionId.Trim();

        // Fixed locale convention: conditionId -> objective text
        return _globalLocale.TryGetValue(id, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
            ? resolved
            : null;
    }


    /// <summary>
    /// Best-effort objective locale resolution for a quest condition.
    ///
    /// Tries common EFT locale key variants:
    /// <list type="number">
    /// <item><description><c>{conditionId}</c></description></item>
    /// <item><description><c>{conditionId} description</c></description></item>
    /// <item><description><c>{conditionId} name</c></description></item>
    /// <item><description><c>{conditionId} title</c></description></item>
    /// </list>
    ///
    /// Returns the first key that resolves to a non-empty value. If nothing resolves, returns <c>(conditionId, null)</c>.
    /// </summary>
    public (string? LocaleKey, string? Text) ResolveObjectiveLocaleBestEffort(string? conditionId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(conditionId))
            return (null, null);

        var cid = conditionId.Trim();
        var keysToTry = new[]
        {
        cid,
        $"{cid} description",
        $"{cid} name",
        $"{cid} title",
    };

        foreach (var key in keysToTry)
        {
            if (_globalLocale.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return (key, value);
        }

        return (cid, null);
    }

    /// <summary>
    /// Resolve objective locale key and text for a quest condition.
    ///
    /// Returns the first locale key that resolves to a non-empty value.
    /// If nothing resolves, returns <c>(conditionId, null)</c> so the caller can still
    /// carry a deterministic locale key for later resolution.
    /// </summary>
    public (string? LocaleKey, string? Text) ResolveObjectiveLocale(string questId, string? conditionId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return (null, null);
        }

        var id = conditionId.Trim();

        // Fixed locale convention: conditionId is the locale key.
        return _globalLocale.TryGetValue(id, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
            ? (id, resolved)
            : (id, null);
    }

    /// <summary>
    /// Debug: return details about which global locale file was loaded.
    /// </summary>
    public (string? DbRoot, string? FilePath, int EntryCount) GetGlobalLocaleDiagnostics()
    {
        EnsureLoaded();
        return (_globalLocaleDbRoot, _globalLocaleFilePath, _globalLocaleEntryCount);
    }

    /// <summary>
    /// Debug: trace all objective-locale keys we try for a condition, and whether each key resolved.
    /// </summary>
    public IReadOnlyList<(string Key, bool Resolved, string? Value)> TraceObjectiveLocaleKeys(string? conditionId)
    {
        EnsureLoaded();

        if (string.IsNullOrWhiteSpace(conditionId))
            return Array.Empty<(string, bool, string?)>();

        var cid = conditionId.Trim();
        var keysToTry = new[]
        {
            cid,
            $"{cid} description",
            $"{cid} name",
            $"{cid} title",
        };

        var results = new List<(string Key, bool Resolved, string? Value)>(keysToTry.Length);
        foreach (var key in keysToTry)
        {
            var resolved = _globalLocale.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
            results.Add((key, resolved, value));
        }

        return results;
    }


    /// <summary>
    /// Debug: return all locale entries that appear to be associated with the given quest id,
    /// plus optional objective/condition ids.
    /// </summary>
    public IReadOnlyList<QuestLocaleEntryDto> DumpQuestLocales(string questId, IEnumerable<string>? conditionIds = null)
    {
        EnsureLoaded();

        var results = new List<QuestLocaleEntryDto>();
        if (string.IsNullOrWhiteSpace(questId))
            return results;

        var id = questId.Trim();

        // Quest-scoped keys typically look like "<questId> name", "<questId> description", etc.
        foreach (var kvp in _globalLocale)
        {
            if (!kvp.Key.StartsWith(id + " ", StringComparison.OrdinalIgnoreCase))
                continue;

            results.Add(new QuestLocaleEntryDto(
                Scope: "quest",
                Key: kvp.Key,
                ConditionId: null,
                Value: kvp.Value,
                Resolved: !string.IsNullOrWhiteSpace(kvp.Value)));
        }

        if (conditionIds is null)
            return results;

        foreach (var cidRaw in conditionIds)
        {
            if (string.IsNullOrWhiteSpace(cidRaw))
                continue;

            var cid = cidRaw.Trim();

            // Common objective string keys: "<conditionId>" and "<conditionId> description"
            var keysToTry = new[]
            {
                cid,
                $"{cid} description",
                $"{cid} name",
                $"{cid} title"
            };

            foreach (var k in keysToTry)
            {
                if (_globalLocale.TryGetValue(k, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    results.Add(new QuestLocaleEntryDto(
                        Scope: "condition",
                        Key: k,
                        ConditionId: cid,
                        Value: value,
                        Resolved: true));
                }
            }
        }

        return results;
    }

    private static bool LooksLikeLocaleKey(string s)
    {
        var parts = s.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            return false;

        var id = parts[0];
        var suffix = parts[1];

        // Accept MongoID (24 hex) and GUID-ish (hex + '-') just in case.
        static bool IsHexOrGuidish(string v)
        {
            var stripped = v.Replace("-", "");
            return stripped.Length >= 20 && stripped.All(Uri.IsHexDigit);
        }

        if (!IsHexOrGuidish(id))
            return false;

        return suffix.Equals("name", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("title", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("description", StringComparison.OrdinalIgnoreCase)
               || suffix.EndsWith("MessageText", StringComparison.OrdinalIgnoreCase);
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


    private static readonly string[] AchievementLocaleSuffixes =
    {
        "name",
        "Name",
        "shortName",
        "ShortName",
        "title",
        "Title",
    };

    private string? ResolveAchievementNameFromLoadedLocale(string id)
    {
        foreach (var suffix in AchievementLocaleSuffixes)
        {
            if (_globalLocale.TryGetValue($"{id} {suffix}", out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        if (_globalLocale.TryGetValue(id, out var direct) && !string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        return null;
    }

    private string? ResolveCustomizationNameFromLoadedLocale(string id)
    {
        if (_globalLocale.TryGetValue($"{id} Name", out var name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        if (_globalLocale.TryGetValue($"{id} ShortName", out var shortName) && !string.IsNullOrWhiteSpace(shortName))
        {
            return shortName;
        }

        if (_globalLocale.TryGetValue(id, out var direct) && !string.IsNullOrWhiteSpace(direct))
        {
            return direct;
        }

        return null;
    }

    private static string? ResolveCustomizationNameFromAnyGlobalLocaleFile(string id)
    {
        foreach (var dbRoot in EnumerateDatabaseRoots())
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

                    if (root.TryGetProperty($"{id} Name", out var nameProp)
                        && nameProp.ValueKind == JsonValueKind.String)
                    {
                        var value = nameProp.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            return value;
                        }
                    }

                    if (root.TryGetProperty($"{id} ShortName", out var shortProp)
                        && shortProp.ValueKind == JsonValueKind.String)
                    {
                        var value = shortProp.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            return value;
                        }
                    }

                    if (root.TryGetProperty(id, out var directProp)
                        && directProp.ValueKind == JsonValueKind.String)
                    {
                        var value = directProp.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            return value;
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

    private static string? ResolveAchievementNameFromAnyGlobalLocaleFile(string id)
    {
        foreach (var dbRoot in EnumerateDatabaseRoots())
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

                    foreach (var suffix in AchievementLocaleSuffixes)
                    {
                        if (root.TryGetProperty($"{id} {suffix}", out var prop)
                            && prop.ValueKind == JsonValueKind.String)
                        {
                            var value = prop.GetString();
                            if (!string.IsNullOrWhiteSpace(value))
                            {
                                return value;
                            }
                        }
                    }

                    if (root.TryGetProperty(id, out var directProp)
                        && directProp.ValueKind == JsonValueKind.String)
                    {
                        var value = directProp.GetString();
                        if (!string.IsNullOrWhiteSpace(value))
                        {
                            return value;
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

    private void EnsureLoaded()
    {
        if (_loaded)
            return;

        // Prevent hot-looping if callers spam before the DB is available.
        // Still allows retry once the DB import finishes within the same server process.
        var now = DateTime.UtcNow;
        if (_loadAttemptCount > 0 && (now - _lastLoadAttemptUtc) < TimeSpan.FromSeconds(1))
            return;

        _lastLoadAttemptUtc = now;
        _loadAttemptCount++;

        string? resolvedDbRoot = null;
        string? resolvedFilePath = null;
        int resolvedEntryCount = 0;

        try
        {
            var language = GetSelectedLanguage();

            // If the locale setting changed since last load, force a reload.
            if (!string.IsNullOrWhiteSpace(_loadedLanguage) && !string.Equals(_loadedLanguage, language, StringComparison.OrdinalIgnoreCase))
            {
                _loaded = false;
                _globalLocale = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _itemTemplates = new Dictionary<string, (string?, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);
            }

            _globalLocale = LoadGlobalLocale(
                language,
                out resolvedDbRoot,
                out resolvedFilePath,
                out resolvedEntryCount);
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

        try
        {
            _itemTemplates = LoadItemTemplates();
        }
        catch (Exception ex)
        {
            _logger.Error($"[QuestBoard] Failed to load item templates: {ex}");
            _itemTemplates = new Dictionary<string, (string?, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);
        }

        var success = (_globalLocaleEntryCount > 0) || (_itemTemplates.Count > 0);

        // Only mark as loaded when we actually have something. This avoids the “run twice” issue
        // where an early, empty load (before DB import finishes) would otherwise be cached for the
        // entire lifetime of the server process.
        if (success)
        {
            _loadedLanguage = GetSelectedLanguage();
            _loaded = true;
            return;
        }

        // Keep _loaded=false so later calls can retry once the database becomes available.
        // Avoid noisy logs here; diagnostics endpoints can reveal why it was empty.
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
                continue;

            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                    dict[prop.Name] = prop.Value.GetString() ?? string.Empty;
            }

            resolvedDbRoot = dbRoot;
            resolvedFilePath = file;
            entryCount = dict.Count;

            return dict;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, string> LoadTraderNames()
    {
        foreach (var dbRoot in EnumerateDatabaseRoots())
        {
            var tradersDir = Path.Combine(dbRoot, "traders");
            if (!Directory.Exists(tradersDir))
                continue;

            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var dir in Directory.EnumerateDirectories(tradersDir))
            {
                var traderId = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(traderId))
                    continue;

                var baseJson = Path.Combine(dir, "base.json");
                if (!File.Exists(baseJson))
                    continue;

                try
                {
                    using var fs = File.OpenRead(baseJson);
                    using var doc = JsonDocument.Parse(fs);

                    if (!doc.RootElement.TryGetProperty("nickname", out var nick) || nick.ValueKind != JsonValueKind.String)
                    {
                        // Some layouts store under "base": { "nickname": ... }
                        if (doc.RootElement.TryGetProperty("base", out var b) &&
                            b.ValueKind == JsonValueKind.Object &&
                            b.TryGetProperty("nickname", out nick) &&
                            nick.ValueKind == JsonValueKind.String)
                        {
                            // ok
                        }
                    }

                    var name = nick.ValueKind == JsonValueKind.String ? nick.GetString() : null;

                    if (string.IsNullOrWhiteSpace(name))
                    {
                        // fallback to "name"
                        if (doc.RootElement.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                            name = n.GetString();
                        else if (doc.RootElement.TryGetProperty("base", out var b) &&
                                 b.ValueKind == JsonValueKind.Object &&
                                 b.TryGetProperty("name", out n) &&
                                 n.ValueKind == JsonValueKind.String)
                            name = n.GetString();
                    }

                    if (!string.IsNullOrWhiteSpace(name))
                        dict[traderId] = name!;
                }
                catch
                {
                    // Ignore individual trader parse errors
                }
            }

            return dict;
        }

        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, (string? Name, string? ShortName, string? InternalName, bool QuestItem)> LoadItemTemplates()
    {
        foreach (var dbRoot in EnumerateDatabaseRoots())
        {
            var file = Path.Combine(dbRoot, "templates", "items.json");
            if (!File.Exists(file))
                continue;

            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                continue;

            var dict = new Dictionary<string, (string?, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);

            foreach (var itemProp in doc.RootElement.EnumerateObject())
            {
                var tpl = itemProp.Name;
                if (string.IsNullOrWhiteSpace(tpl))
                    continue;

                if (itemProp.Value.ValueKind != JsonValueKind.Object)
                    continue;

                var obj = itemProp.Value;

                string? name = null;
                string? shortName = null;
                string? internalName = null;
                var questItem = false;

                // Many item templates include a "_name" field (internal), plus "_props" metadata.
                if (obj.TryGetProperty("_name", out var n) && n.ValueKind == JsonValueKind.String)
                    internalName = n.GetString();

                if (obj.TryGetProperty("_props", out var props) && props.ValueKind == JsonValueKind.Object)
                {
                    if (props.TryGetProperty("QuestItem", out var qi) && (qi.ValueKind == JsonValueKind.True || qi.ValueKind == JsonValueKind.False))
                        questItem = qi.GetBoolean();
                    if (props.TryGetProperty("Name", out var pn) && pn.ValueKind == JsonValueKind.String)
                        name = pn.GetString();
                    if (props.TryGetProperty("ShortName", out var ps) && ps.ValueKind == JsonValueKind.String)
                        shortName = ps.GetString();
                }

                dict[tpl] = (name, shortName, internalName, questItem);
            }

            return dict;
        }

        return new Dictionary<string, (string?, string?, string?, bool)>(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> EnumerateDatabaseRoots()
    {
        // Mirror the robust DB probing approach used by the map catalog provider.
        var root = AppContext.BaseDirectory;

        yield return Path.Combine(root, "SPT_Data", "database");
        yield return Path.Combine(root, "Aki_Data", "Server", "database");
        yield return Path.Combine(root, "SPT_Data", "Server", "database");
        yield return Path.Combine(root, "database");
    }
}
