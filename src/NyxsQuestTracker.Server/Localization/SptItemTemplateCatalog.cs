using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptItemTemplateCatalog
{
    private const int MaxAncestorDepth = 64;
    private readonly TemplateTable _templates;
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _ancestorChainCache = new(StringComparer.OrdinalIgnoreCase);

    public SptItemTemplateCatalog(TemplateTable templates)
    {
        _templates = templates;
    }

    public bool TryGet(string itemTpl, out ItemTemplateLocaleMetadata metadata)
    {
        metadata = default!;
        if (!TryGetTemplate(itemTpl, out var template))
        {
            return false;
        }

        var properties = template.Properties;
        metadata = new ItemTemplateLocaleMetadata(
            properties?.Name,
            properties?.ShortName,
            template.Name,
            properties?.QuestItem ?? false,
            properties?.Grids?.Any() == true);

        return true;
    }

    public bool TryGetTemplateMaxDurability(string itemTpl, out double maxDurability)
    {
        maxDurability = 0d;
        if (!TryGetTemplate(itemTpl, out var template))
        {
            return false;
        }

        var properties = template.Properties;
        if (properties is null)
        {
            return false;
        }

        var rawMaxDurability = properties.MaxDurability;
        if (rawMaxDurability is > 0d && double.IsFinite(rawMaxDurability.Value))
        {
            maxDurability = rawMaxDurability.Value;
            return true;
        }

        var rawDurability = properties.Durability;
        if (rawDurability is > 0d && double.IsFinite(rawDurability.Value))
        {
            maxDurability = rawDurability.Value;
            return true;
        }

        return false;
    }

    public bool TryGetKeyMaxUses(string itemTpl, out int maxUses)
    {
        maxUses = 0;
        if (!TryGetTemplate(itemTpl, out var template))
        {
            return false;
        }

        var rawMaxUses = template.Properties?.MaximumNumberOfUsage;
        if (rawMaxUses is > 0)
        {
            maxUses = rawMaxUses.Value;
            return true;
        }

        return false;
    }

    private bool TryGetTemplate(string? itemTpl, out TemplateItem template)
    {
        template = default!;
        var normalized = itemTpl?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || !MongoId.IsValidMongoId(normalized))
        {
            return false;
        }

        if (!_templates.Items.TryGetValue(new MongoId(normalized.ToLowerInvariant()), out var found) || found is null)
        {
            return false;
        }

        template = found;
        return true;
    }

    public IReadOnlyList<string> GetAncestorChain(string itemTpl)
    {
        var normalized = itemTpl?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || !MongoId.IsValidMongoId(normalized))
        {
            return Array.Empty<string>();
        }

        var key = normalized.ToLowerInvariant();
        if (_ancestorChainCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var chain = BuildAncestorChain(key);
        if (chain.Count > 0)
        {
            _ancestorChainCache.TryAdd(key, chain);
        }

        return chain;
    }

    public bool IsInCategory(string itemTpl, string categoryId)
    {
        if (string.IsNullOrWhiteSpace(categoryId))
        {
            return false;
        }

        var normalizedCategory = categoryId.Trim();
        var chain = GetAncestorChain(itemTpl);
        for (var i = 0; i < chain.Count; i++)
        {
            if (string.Equals(chain[i], normalizedCategory, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private IReadOnlyList<string> BuildAncestorChain(string normalizedLowerTpl)
    {
        if (!_templates.Items.ContainsKey(new MongoId(normalizedLowerTpl)))
        {
            return Array.Empty<string>();
        }

        var chain = new List<string>(8);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var current = normalizedLowerTpl;

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (string.IsNullOrWhiteSpace(current)
                || !MongoId.IsValidMongoId(current)
                || !visited.Add(current))
            {
                break;
            }

            chain.Add(current);

            if (!_templates.Items.TryGetValue(new MongoId(current), out var template)
                || template is null
                || template.Parent.IsEmpty)
            {
                break;
            }

            current = template.Parent.ToString().ToLowerInvariant();
        }

        return chain;
    }
}

public sealed record ItemTemplateLocaleMetadata(
    string? Name,
    string? ShortName,
    string? InternalName,
    bool QuestItem,
    bool HasStorageGrid);
