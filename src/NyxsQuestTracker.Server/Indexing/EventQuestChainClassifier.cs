using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Indexing;

public static class EventQuestChainClassifier
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;

    public static EventQuestClassificationResult Classify(
        IEnumerable<EventQuestGraphNode> quests,
        EventQuestClassificationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(quests);
        ArgumentNullException.ThrowIfNull(snapshot);

        var prerequisitesByQuestId = NormalizeGraph(quests);
        var dependentsByQuestId = BuildDependents(prerequisitesByQuestId);
        var hints = NormalizeHints(snapshot.CategoryHints ?? []);
        var injectedGates = NormalizeGates(snapshot.InjectedGates ?? []);
        var allGates = CloneGates(injectedGates);

        MergeGates(allGates, snapshot.AdditionalGates ?? []);

        // SPT's injected ids are offer gates. Legacy catalogs instead listed arbitrary
        // members of a chain, so only ids not already covered by an injected gate are
        // promoted to gates of their own.
        var injectedClosure = new HashSet<string>(IdComparer);
        foreach (var gateId in injectedGates.Keys.OrderBy(id => id, IdComparer))
        {
            injectedClosure.UnionWith(BuildDescendantClosure(gateId, dependentsByQuestId));
        }

        foreach (var legacyQuestId in hints
                     .Where(hint => hint.Source == EventQuestCategoryHintSource.Legacy)
                     .Select(hint => hint.QuestId)
                     .Distinct(IdComparer)
                     .OrderBy(id => id, IdComparer))
        {
            if (!injectedClosure.Contains(legacyQuestId))
            {
                EnsureGate(allGates, legacyQuestId);
            }
        }

        var orderedGateIds = allGates.Keys.OrderBy(id => id, IdComparer).ToArray();
        if (orderedGateIds.Length == 0)
        {
            return EmptyResult(snapshot.Revision);
        }

        var closures = orderedGateIds
            .Select(gateId => BuildDescendantClosure(gateId, dependentsByQuestId))
            .ToArray();
        var components = BuildAtomicComponents(closures);
        var metadata = new SortedDictionary<string, QuestEventMetadataDto>(IdComparer);

        foreach (var componentGateIndexes in components)
        {
            var componentQuestIds = new HashSet<string>(IdComparer);
            foreach (var gateIndex in componentGateIndexes)
            {
                componentQuestIds.UnionWith(closures[gateIndex]);
            }

            var componentGateIds = componentGateIndexes
                .Select(index => orderedGateIds[index])
                .OrderBy(id => id, IdComparer)
                .ToArray();
            var categories = ResolveCategories(componentQuestIds, componentGateIds, allGates, hints);
            var gateSet = new HashSet<string>(componentGateIds, IdComparer);

            // A gate that is absent from the quest database can still lead to known
            // dependents, but it must not invent a quest in the resulting index.
            foreach (var questId in componentQuestIds
                         .Where(prerequisitesByQuestId.ContainsKey)
                         .OrderBy(id => id, IdComparer))
            {
                metadata[questId] = new QuestEventMetadataDto(
                    IsOfferGate: gateSet.Contains(questId),
                    GateQuestIds: componentGateIds,
                    Categories: categories);
            }
        }

        return new EventQuestClassificationResult(
            snapshot.Revision ?? string.Empty,
            new ReadOnlyDictionary<string, QuestEventMetadataDto>(metadata));
    }

    private static EventQuestClassificationResult EmptyResult(string? revision)
        => new(
            revision ?? string.Empty,
            new ReadOnlyDictionary<string, QuestEventMetadataDto>(
                new SortedDictionary<string, QuestEventMetadataDto>(IdComparer)));

    private static SortedDictionary<string, HashSet<string>> NormalizeGraph(IEnumerable<EventQuestGraphNode> quests)
    {
        var graph = new SortedDictionary<string, HashSet<string>>(IdComparer);
        foreach (var node in quests
                     .Where(node => node is not null && !string.IsNullOrWhiteSpace(node.QuestId))
                     .OrderBy(node => node.QuestId.Trim(), StringComparer.Ordinal))
        {
            var questId = node.QuestId.Trim();
            if (!graph.TryGetValue(questId, out var prerequisites))
            {
                prerequisites = new HashSet<string>(IdComparer);
                graph.Add(questId, prerequisites);
            }

            foreach (var prerequisiteId in node.PrerequisiteQuestIds ?? [])
            {
                if (!string.IsNullOrWhiteSpace(prerequisiteId))
                {
                    prerequisites.Add(prerequisiteId.Trim());
                }
            }
        }

        return graph;
    }

    private static Dictionary<string, IReadOnlyList<string>> BuildDependents(
        IReadOnlyDictionary<string, HashSet<string>> prerequisitesByQuestId)
    {
        var mutable = new Dictionary<string, HashSet<string>>(IdComparer);
        foreach (var (questId, prerequisiteIds) in prerequisitesByQuestId)
        {
            foreach (var prerequisiteId in prerequisiteIds)
            {
                if (!mutable.TryGetValue(prerequisiteId, out var dependents))
                {
                    dependents = new HashSet<string>(IdComparer);
                    mutable.Add(prerequisiteId, dependents);
                }

                dependents.Add(questId);
            }
        }

        return mutable.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value.OrderBy(id => id, IdComparer).ToArray(),
            IdComparer);
    }

    private static HashSet<string> BuildDescendantClosure(
        string gateQuestId,
        IReadOnlyDictionary<string, IReadOnlyList<string>> dependentsByQuestId)
    {
        var closure = new HashSet<string>(IdComparer);
        var pending = new Stack<string>();
        pending.Push(gateQuestId);

        while (pending.Count > 0)
        {
            var questId = pending.Pop();
            if (!closure.Add(questId) || !dependentsByQuestId.TryGetValue(questId, out var dependents))
            {
                continue;
            }

            for (var index = dependents.Count - 1; index >= 0; index--)
            {
                pending.Push(dependents[index]);
            }
        }

        return closure;
    }

    private static IReadOnlyList<IReadOnlyList<int>> BuildAtomicComponents(IReadOnlyList<HashSet<string>> closures)
    {
        var sets = new DisjointSet(closures.Count);
        var firstGateByQuestId = new Dictionary<string, int>(IdComparer);

        for (var gateIndex = 0; gateIndex < closures.Count; gateIndex++)
        {
            foreach (var questId in closures[gateIndex].OrderBy(id => id, IdComparer))
            {
                if (firstGateByQuestId.TryGetValue(questId, out var otherGateIndex))
                {
                    sets.Union(gateIndex, otherGateIndex);
                }
                else
                {
                    firstGateByQuestId.Add(questId, gateIndex);
                }
            }
        }

        return Enumerable.Range(0, closures.Count)
            .GroupBy(sets.Find)
            .Select(group => (IReadOnlyList<int>)group.OrderBy(index => index).ToArray())
            .OrderBy(group => group[0])
            .ToArray();
    }

    private static IReadOnlyList<string> ResolveCategories(
        IReadOnlySet<string> componentQuestIds,
        IReadOnlyList<string> componentGateIds,
        IReadOnlyDictionary<string, HashSet<string>> gates,
        IReadOnlyList<EventQuestCategoryHint> hints)
    {
        var explicitCategories = CollectHintCategories(
            hints,
            componentQuestIds,
            hint => hint.Source == EventQuestCategoryHintSource.Explicit);
        if (explicitCategories.Count > 0)
        {
            return SortCategories(explicitCategories);
        }

        var nonGeneralLegacyCategories = CollectHintCategories(
            hints,
            componentQuestIds,
            hint => hint.Source == EventQuestCategoryHintSource.Legacy
                && !string.Equals(hint.Category, EventQuestCategoryTokens.General, StringComparison.OrdinalIgnoreCase));
        if (nonGeneralLegacyCategories.Count > 0)
        {
            return SortCategories(nonGeneralLegacyCategories);
        }

        var gateCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var gateId in componentGateIds)
        {
            if (gates.TryGetValue(gateId, out var categories))
            {
                gateCategories.UnionWith(categories);
            }
        }

        if (gateCategories.Count > 0)
        {
            return SortCategories(gateCategories);
        }

        var legacyGeneralCategories = CollectHintCategories(
            hints,
            componentQuestIds,
            hint => hint.Source == EventQuestCategoryHintSource.Legacy
                && string.Equals(hint.Category, EventQuestCategoryTokens.General, StringComparison.OrdinalIgnoreCase));

        return legacyGeneralCategories.Count > 0
            ? SortCategories(legacyGeneralCategories)
            : [EventQuestCategoryTokens.General];
    }

    private static HashSet<string> CollectHintCategories(
        IEnumerable<EventQuestCategoryHint> hints,
        IReadOnlySet<string> componentQuestIds,
        Func<EventQuestCategoryHint, bool> predicate)
    {
        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hint in hints)
        {
            if (componentQuestIds.Contains(hint.QuestId) && predicate(hint))
            {
                categories.Add(hint.Category);
            }
        }

        return categories;
    }

    private static IReadOnlyList<string> SortCategories(IEnumerable<string> categories)
        => categories.OrderBy(category => category, StringComparer.OrdinalIgnoreCase).ToArray();

    private static SortedDictionary<string, HashSet<string>> NormalizeGates(
        IEnumerable<EventQuestGateDefinition> gates)
    {
        var normalized = new SortedDictionary<string, HashSet<string>>(IdComparer);
        MergeGates(normalized, gates);
        return normalized;
    }

    private static SortedDictionary<string, HashSet<string>> CloneGates(
        IReadOnlyDictionary<string, HashSet<string>> gates)
    {
        var clone = new SortedDictionary<string, HashSet<string>>(IdComparer);
        foreach (var (questId, categories) in gates)
        {
            clone.Add(questId, new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase));
        }

        return clone;
    }

    private static void MergeGates(
        IDictionary<string, HashSet<string>> destination,
        IEnumerable<EventQuestGateDefinition> gates)
    {
        foreach (var gate in gates
                     .Where(gate => gate is not null && !string.IsNullOrWhiteSpace(gate.QuestId))
                     .OrderBy(gate => gate.QuestId.Trim(), StringComparer.Ordinal))
        {
            var questId = gate.QuestId.Trim();
            var categories = EnsureGate(destination, questId);
            foreach (var category in gate.Categories ?? [])
            {
                var normalizedCategory = NormalizeCategory(category);
                if (normalizedCategory is not null)
                {
                    categories.Add(normalizedCategory);
                }
            }
        }
    }

    private static HashSet<string> EnsureGate(IDictionary<string, HashSet<string>> gates, string questId)
    {
        if (!gates.TryGetValue(questId, out var categories))
        {
            categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            gates.Add(questId, categories);
        }

        return categories;
    }

    private static IReadOnlyList<EventQuestCategoryHint> NormalizeHints(
        IEnumerable<EventQuestCategoryHint> hints)
    {
        var normalized = new List<EventQuestCategoryHint>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var hint in hints
                     .Where(hint => hint is not null && !string.IsNullOrWhiteSpace(hint.QuestId))
                     .OrderBy(hint => hint.QuestId.Trim(), StringComparer.Ordinal)
                     .ThenBy(hint => hint.Source)
                     .ThenBy(hint => hint.Category, StringComparer.OrdinalIgnoreCase))
        {
            var category = NormalizeCategory(hint.Category);
            if (category is null)
            {
                continue;
            }

            var questId = hint.QuestId.Trim();
            var dedupeKey = $"{questId.ToUpperInvariant()}\u001f{(int)hint.Source}\u001f{category.ToUpperInvariant()}";
            if (seen.Add(dedupeKey))
            {
                normalized.Add(new EventQuestCategoryHint(questId, category, hint.Source));
            }
        }

        return normalized;
    }

    internal static string? NormalizeCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return null;
        }

        var token = new string(category
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

        return token switch
        {
            "" or "none" => null,
            "general" or "misc" or "miscellaneous" => EventQuestCategoryTokens.General,
            "christmas" or "xmas" => EventQuestCategoryTokens.Christmas,
            "halloween" => EventQuestCategoryTokens.Halloween,
            "mortar" or "mortarstrike" or "mortarstrikes" => EventQuestCategoryTokens.MortarStrikes,
            _ => token
        };
    }

    private sealed class DisjointSet
    {
        private readonly int[] _parent;
        private readonly byte[] _rank;

        internal DisjointSet(int count)
        {
            _parent = Enumerable.Range(0, count).ToArray();
            _rank = new byte[count];
        }

        internal int Find(int item)
        {
            if (_parent[item] != item)
            {
                _parent[item] = Find(_parent[item]);
            }

            return _parent[item];
        }

        internal void Union(int left, int right)
        {
            var leftRoot = Find(left);
            var rightRoot = Find(right);
            if (leftRoot == rightRoot)
            {
                return;
            }

            if (_rank[leftRoot] < _rank[rightRoot])
            {
                _parent[leftRoot] = rightRoot;
            }
            else if (_rank[leftRoot] > _rank[rightRoot])
            {
                _parent[rightRoot] = leftRoot;
            }
            else
            {
                _parent[rightRoot] = leftRoot;
                _rank[leftRoot]++;
            }
        }
    }
}
