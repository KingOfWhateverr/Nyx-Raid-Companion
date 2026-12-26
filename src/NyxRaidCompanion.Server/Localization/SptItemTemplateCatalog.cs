using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptItemTemplateCatalog
{
    private const int MaxAncestorDepth = 64;
    private readonly TemplateTable _templates;
    private volatile ConcurrentDictionary<string, IReadOnlyList<string>> _ancestorChainCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _descendantGate = new();
    private DescendantIndex? _descendantIndex;

    public void Invalidate()
    {
        lock (_descendantGate)
        {
            _ancestorChainCache = new(StringComparer.OrdinalIgnoreCase);
            Volatile.Write(ref _descendantIndex, null);
        }
    }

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

    public bool TryGetParentId(string itemTpl, out string parentId)
    {
        parentId = string.Empty;
        if (!TryGetTemplate(itemTpl, out var template) || template.Parent.IsEmpty)
        {
            return false;
        }

        var raw = template.Parent.ToString().Trim();
        if (raw.Length == 0)
        {
            return false;
        }

        parentId = raw;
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
        var chains = _ancestorChainCache;
        if (chains.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var chain = BuildAncestorChain(key);
        if (chain.Count > 0)
        {
            chains.TryAdd(key, chain);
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

    public bool IsCategoryNode(string? itemTpl)
    {
        if (!TryGetTemplate(itemTpl, out var template))
        {
            return false;
        }

        if (string.Equals(template.Type, "Node", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(template.Type))
        {
            return false;
        }

        var normalized = itemTpl!.Trim().ToLowerInvariant();
        return EnsureDescendantIndex().ChildrenByParent.TryGetValue(normalized, out var children) && children.Count > 0;
    }

    public IReadOnlyList<string> GetConcreteDescendantTemplateIds(string? itemOrCategoryTpl)
    {
        var normalized = itemOrCategoryTpl?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || !MongoId.IsValidMongoId(normalized))
        {
            return Array.Empty<string>();
        }

        var rootKey = normalized.ToLowerInvariant();
        var index = EnsureDescendantIndex();
        if (!index.ChildrenByParent.TryGetValue(rootKey, out var directChildren) || directChildren.Count == 0)
        {
            return Array.Empty<string>();
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootKey };
        var queue = new Queue<(string Id, int Depth)>();
        foreach (var child in directChildren)
        {
            if (visited.Add(child))
            {
                queue.Enqueue((child, 1));
            }
        }

        var concrete = new List<string>();
        while (queue.Count > 0)
        {
            var (currentId, depth) = queue.Dequeue();
            var hasChildren = index.ChildrenByParent.TryGetValue(currentId, out var grandChildren) && grandChildren.Count > 0;

            TemplateItem? currentTemplate = null;
            if (MongoId.IsValidMongoId(currentId))
            {
                _templates.Items.TryGetValue(new MongoId(currentId), out currentTemplate);
            }

            var isNode = string.Equals(currentTemplate?.Type, "Node", StringComparison.OrdinalIgnoreCase);
            var isExplicitItem = string.Equals(currentTemplate?.Type, "Item", StringComparison.OrdinalIgnoreCase);
            if (!isNode && (isExplicitItem || !hasChildren))
            {
                concrete.Add(currentId);
            }

            if (hasChildren && depth < MaxAncestorDepth)
            {
                foreach (var grandChild in grandChildren!)
                {
                    if (visited.Add(grandChild))
                    {
                        queue.Enqueue((grandChild, depth + 1));
                    }
                }
            }
        }

        return concrete;
    }

    internal bool IsItemFunctional(ParsedInventoryItem rootItem, ParsedPmcInventory inventory)
    {
        ArgumentNullException.ThrowIfNull(rootItem);
        ArgumentNullException.ThrowIfNull(inventory);

        if (!TryGetTemplate(rootItem.TemplateId, out _))
        {
            return true;
        }

        HashSet<string>? visited = null;
        if (!string.IsNullOrEmpty(rootItem.Id))
        {
            visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootItem.Id };
        }

        var pending = new Stack<(ParsedInventoryItem Item, int Depth)>();
        pending.Push((rootItem, 0));

        while (pending.TryPop(out var current))
        {
            if (current.Depth >= MaxAncestorDepth || !TryGetTemplate(current.Item.TemplateId, out var template))
            {
                continue;
            }

            List<ParsedInventoryItem>? children = null;
            if (!string.IsNullOrEmpty(current.Item.Id))
            {
                inventory.ChildrenByParentId.TryGetValue(current.Item.Id, out children);
            }

            var slots = template.Properties?.Slots;
            if (slots is not null)
            {
                foreach (var slot in slots)
                {
                    if (slot is null || slot.Required != true || string.IsNullOrWhiteSpace(slot.Name))
                    {
                        continue;
                    }

                    var satisfied = false;
                    if (children is { Count: > 0 })
                    {
                        foreach (var child in children)
                        {
                            if (string.Equals(child.SlotId, slot.Name, StringComparison.OrdinalIgnoreCase)
                                && IsAllowedBySlotFilters(child.TemplateId, slot.Properties?.Filters))
                            {
                                satisfied = true;
                                break;
                            }
                        }
                    }

                    if (!satisfied)
                    {
                        return false;
                    }
                }
            }

            if (children is not { Count: > 0 })
            {
                continue;
            }

            var grids = template.Properties?.Grids;
            foreach (var child in children)
            {
                if (IsAmmoOrStorageGridChild(child.SlotId, grids))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(child.Id))
                {
                    visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    if (!visited.Add(child.Id))
                    {
                        continue;
                    }
                }

                pending.Push((child, current.Depth + 1));
            }
        }

        return true;
    }

    private bool IsAllowedBySlotFilters(string childTemplateId, IEnumerable<SlotFilter>? filters)
    {
        if (filters is null)
        {
            return true;
        }

        var hasFilterConstraint = false;
        var trimmed = childTemplateId?.Trim();
        var isValidMongo = !string.IsNullOrWhiteSpace(trimmed) && MongoId.IsValidMongoId(trimmed);
        var childMongoId = isValidMongo ? new MongoId(trimmed!.ToLowerInvariant()) : default;

        foreach (var filter in filters)
        {
            if (filter?.Filter is not { Count: > 0 } allowedSet)
            {
                continue;
            }

            hasFilterConstraint = true;
            if (isValidMongo && allowedSet.Contains(childMongoId))
            {
                return true;
            }
        }

        if (!hasFilterConstraint)
        {
            return true;
        }

        if (!isValidMongo)
        {
            return false;
        }

        var ancestors = GetAncestorChain(trimmed!);
        for (var i = 1; i < ancestors.Count; i++)
        {
            var ancestorId = new MongoId(ancestors[i]);
            foreach (var filter in filters)
            {
                if (filter?.Filter?.Contains(ancestorId) == true)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsAmmoOrStorageGridChild(string? slotId, IEnumerable<Grid>? grids)
    {
        if (string.IsNullOrWhiteSpace(slotId))
        {
            return false;
        }

        if (slotId.StartsWith("patron_in_weapon", StringComparison.OrdinalIgnoreCase)
            || string.Equals(slotId, "cartridges", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return grids?.Any(grid => string.Equals(grid?.Name, slotId, StringComparison.OrdinalIgnoreCase)) == true;
    }

    private DescendantIndex EnsureDescendantIndex()
    {
        var currentCount = _templates.Items.Count;
        var cached = Volatile.Read(ref _descendantIndex);
        if (cached is not null && cached.SourceCount == currentCount)
        {
            return cached;
        }

        lock (_descendantGate)
        {
            currentCount = _templates.Items.Count;
            cached = _descendantIndex;
            if (cached is not null && cached.SourceCount == currentCount)
            {
                return cached;
            }

            var childrenByParent = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, template) in _templates.Items)
            {
                if (template is null || id.IsEmpty || template.Parent.IsEmpty)
                {
                    continue;
                }

                var childId = id.ToString().ToLowerInvariant();
                var parentId = template.Parent.ToString().ToLowerInvariant();
                if (!MongoId.IsValidMongoId(childId)
                    || !MongoId.IsValidMongoId(parentId)
                    || string.Equals(childId, parentId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!childrenByParent.TryGetValue(parentId, out var list))
                {
                    list = new List<string>(4);
                    childrenByParent[parentId] = list;
                }

                list.Add(childId);
            }

            cached = new DescendantIndex(currentCount, childrenByParent);
            Volatile.Write(ref _descendantIndex, cached);
            return cached;
        }
    }

    private sealed record DescendantIndex(
        int SourceCount,
        Dictionary<string, List<string>> ChildrenByParent);
}

public sealed record ItemTemplateLocaleMetadata(
    string? Name,
    string? ShortName,
    string? InternalName,
    bool TaskItem,
    bool HasStorageGrid);
