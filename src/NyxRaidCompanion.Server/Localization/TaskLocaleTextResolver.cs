using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Localization;

// Quest-specific text takes precedence over global strings, with English filling missing keys.
// Rebuild the merged lookup when the locale changes or the catalog reloads.
[Injectable(InjectionType.Singleton)]
public sealed class TaskLocaleTextResolver
{
    private readonly SptLocaleCatalog _catalog;

    private readonly TemplateTable? _templates;
    private readonly object _gate = new();
    private long _generation = -1;
    private string? _locale;
    private Dictionary<string, string> _questText = new(StringComparer.OrdinalIgnoreCase);

    public TaskLocaleTextResolver(SptLocaleCatalog catalog, TemplateTable? templates = null)
    {
        _catalog = catalog;
        _templates = templates;
    }

    private string? Lookup(string key)
    {
        if (_templates?.Quests is { } quests)
        {
            var locale = _catalog.ActiveLocaleCode;
            var generation = _catalog.LoadGeneration;
            lock (_gate)
            {
                if (_generation != generation || _locale != locale)
                {
                    var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    void AddLocale(string code)
                    {
                        foreach (var quest in quests.Values)
                        {
                            if (quest?.Localization?.GetValueOrDefault(code) is not { } entries) continue;
                            foreach (var (id, text) in entries)
                            {
                                if (!string.IsNullOrWhiteSpace(text)) merged.TryAdd(id, text);
                            }
                        }
                    }

                    AddLocale(locale);
                    if (locale != "en") AddLocale("en");
                    _questText = merged;
                    _generation = generation;
                    _locale = locale;
                }

                if (_questText.TryGetValue(key, out var text)) return text;
            }
        }

        return _catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    }

    public string? TaskDescriptionOrNull(string taskId)
        => string.IsNullOrWhiteSpace(taskId) ? null : Lookup($"{taskId} description")?.Trim();

    public string TaskNameOrId(string taskId, string? nameOrLocaleKey)
    {
        if (string.IsNullOrWhiteSpace(taskId))
        {
            return taskId;
        }

        var candidate = string.IsNullOrWhiteSpace(nameOrLocaleKey) ? taskId : nameOrLocaleKey.Trim();
        if (Lookup(candidate) is { } resolved)
        {
            return resolved;
        }

        var keysToTry = new[]
        {
            $"{taskId} name",
            $"{taskId} title",
            $"{candidate} name",
            $"{candidate} title",
        };

        foreach (var key in keysToTry)
        {
            if (Lookup(key) is { } name)
            {
                return name;
            }
        }

        if (!LooksLikeLocaleKey(candidate) && candidate.Contains(' ') && candidate.Length >= 3)
        {
            return candidate;
        }

        return taskId;
    }

    public string? ObjectiveTextOrNull(string taskId, string? conditionId)
        => ResolveObjectiveLocale(taskId, conditionId).Text;

    public (string? LocaleKey, string? Text) ResolveObjectiveLocaleBestEffort(string? conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return (null, null);
        }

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
            if (Lookup(key) is { } value)
            {
                return (key, value);
            }
        }

        return (cid, null);
    }

    public (string? LocaleKey, string? Text) ResolveObjectiveLocale(string taskId, string? conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return (null, null);
        }

        var id = conditionId.Trim();
        return (id, Lookup(id));
    }

    private static bool LooksLikeLocaleKey(string s)
    {
        var parts = s.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
        {
            return false;
        }

        var id = parts[0];
        var suffix = parts[1];

        static bool IsHexOrGuidish(string value)
        {
            var stripped = value.Replace("-", string.Empty);
            return stripped.Length >= 20 && stripped.All(Uri.IsHexDigit);
        }

        if (!IsHexOrGuidish(id))
        {
            return false;
        }

        return suffix.Equals("name", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("title", StringComparison.OrdinalIgnoreCase)
               || suffix.Equals("description", StringComparison.OrdinalIgnoreCase)
               || suffix.EndsWith("MessageText", StringComparison.OrdinalIgnoreCase);
    }
}
