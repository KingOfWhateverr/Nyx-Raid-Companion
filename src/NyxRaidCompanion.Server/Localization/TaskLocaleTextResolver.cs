using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Localization;

// Resolves task and objective text from the global locale catalog.
[Injectable(InjectionType.Singleton)]
public sealed class TaskLocaleTextResolver
{
    private readonly SptLocaleCatalog _catalog;

    public TaskLocaleTextResolver(SptLocaleCatalog catalog, TemplateTable? templates = null)
    {
        _catalog = catalog;
        _ = templates;
    }

    private string? Lookup(string key)
        => _catalog.TryGetGlobalLocaleValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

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
