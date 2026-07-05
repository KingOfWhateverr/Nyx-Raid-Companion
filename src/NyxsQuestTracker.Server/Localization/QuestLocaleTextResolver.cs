using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class QuestLocaleTextResolver
{
    private readonly SptLocaleCatalog _catalog;

    public QuestLocaleTextResolver(SptLocaleCatalog catalog)
    {
        _catalog = catalog;
    }

    public string QuestNameOrId(string questId, string? nameOrLocaleKey)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return questId;
        }

        if (string.IsNullOrWhiteSpace(nameOrLocaleKey))
        {
            return questId;
        }

        var candidate = nameOrLocaleKey.Trim();
        if (_catalog.TryGetGlobalLocaleValue(candidate, out var resolved) && !string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        var keysToTry = new[]
        {
            $"{questId} name",
            $"{questId} title",
            $"{candidate} name",
            $"{candidate} title",
        };

        foreach (var key in keysToTry)
        {
            if (_catalog.TryGetGlobalLocaleValue(key, out resolved) && !string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        if (!LooksLikeLocaleKey(candidate) && candidate.Contains(' ') && candidate.Length >= 3)
        {
            return candidate;
        }

        return questId;
    }

    public string? ObjectiveTextOrNull(string questId, string? conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return null;
        }

        var id = conditionId.Trim();
        return _catalog.TryGetGlobalLocaleValue(id, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
            ? resolved
            : null;
    }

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
            if (_catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return (key, value);
            }
        }

        return (cid, null);
    }

    public (string? LocaleKey, string? Text) ResolveObjectiveLocale(string questId, string? conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return (null, null);
        }

        var id = conditionId.Trim();
        return _catalog.TryGetGlobalLocaleValue(id, out var resolved) && !string.IsNullOrWhiteSpace(resolved)
            ? (id, resolved)
            : (id, null);
    }

    public IReadOnlyList<(string Key, bool Resolved, string? Value)> TraceObjectiveLocaleKeys(string? conditionId)
    {
        if (string.IsNullOrWhiteSpace(conditionId))
        {
            return Array.Empty<(string, bool, string?)>();
        }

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
            var resolved = _catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value);
            results.Add((key, resolved, value));
        }

        return results;
    }

    public IReadOnlyList<QuestLocaleEntryDto> DumpQuestLocales(string questId, IEnumerable<string>? conditionIds = null)
    {
        var results = new List<QuestLocaleEntryDto>();
        if (string.IsNullOrWhiteSpace(questId))
        {
            return results;
        }

        var id = questId.Trim();
        foreach (var kvp in _catalog.GetLoadedGlobalLocale())
        {
            if (!kvp.Key.StartsWith(id + " ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            results.Add(new QuestLocaleEntryDto("quest", kvp.Key, null, kvp.Value, !string.IsNullOrWhiteSpace(kvp.Value)));
        }

        if (conditionIds is null)
        {
            return results;
        }

        foreach (var cidRaw in conditionIds)
        {
            if (string.IsNullOrWhiteSpace(cidRaw))
            {
                continue;
            }

            var cid = cidRaw.Trim();
            var keysToTry = new[]
            {
                cid,
                $"{cid} description",
                $"{cid} name",
                $"{cid} title",
            };

            foreach (var key in keysToTry)
            {
                if (_catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                {
                    results.Add(new QuestLocaleEntryDto("condition", key, cid, value, true));
                }
            }
        }

        return results;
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
