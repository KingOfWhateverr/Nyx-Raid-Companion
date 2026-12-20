using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.Server.Indexing;

public static class EventTaskChainClassifier
{
    private static readonly StringComparer IdComparer = StringComparer.OrdinalIgnoreCase;

    public static EventTaskClassificationResult Classify(
        IEnumerable<EventTaskGraphNode> tasks,
        EventTaskClassificationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(snapshot);

        var prerequisitesByTaskId = NormalizeGraph(tasks);
        var dependentsByTaskId = BuildDependents(prerequisitesByTaskId);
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
            injectedClosure.UnionWith(BuildDescendantClosure(gateId, dependentsByTaskId));
        }

        foreach (var legacyTaskId in hints
                     .Where(hint => hint.Source == EventTaskCategoryHintSource.Legacy)
                     .Select(hint => hint.TaskId)
                     .Distinct(IdComparer)
                     .OrderBy(id => id, IdComparer))
        {
            if (!injectedClosure.Contains(legacyTaskId))
            {
                EnsureGate(allGates, legacyTaskId);
            }
        }

        var orderedGateIds = allGates.Keys.OrderBy(id => id, IdComparer).ToArray();
        if (orderedGateIds.Length == 0)
        {
            return EmptyResult(snapshot.Revision);
        }

        var closures = orderedGateIds
            .Select(gateId => BuildDescendantClosure(gateId, dependentsByTaskId))
            .ToArray();
        var components = BuildAtomicComponents(closures);
        var metadata = new SortedDictionary<string, TaskEventMetadataDto>(IdComparer);

        foreach (var componentGateIndexes in components)
        {
            var componentTaskIds = new HashSet<string>(IdComparer);
            foreach (var gateIndex in componentGateIndexes)
            {
                componentTaskIds.UnionWith(closures[gateIndex]);
            }

            var componentGateIds = componentGateIndexes
                .Select(index => orderedGateIds[index])
                .OrderBy(id => id, IdComparer)
                .ToArray();
            var categories = ResolveCategories(componentTaskIds, componentGateIds, allGates, hints);
            var gateSet = new HashSet<string>(componentGateIds, IdComparer);

            // A gate that is absent from the task database can still lead to known
            // dependents, but it must not invent a task in the resulting index.
            foreach (var taskId in componentTaskIds
                         .Where(prerequisitesByTaskId.ContainsKey)
                         .OrderBy(id => id, IdComparer))
            {
                metadata[taskId] = new TaskEventMetadataDto(
                    IsOfferGate: gateSet.Contains(taskId),
                    GateTaskIds: componentGateIds,
                    Categories: categories);
            }
        }

        return new EventTaskClassificationResult(
            snapshot.Revision ?? string.Empty,
            new ReadOnlyDictionary<string, TaskEventMetadataDto>(metadata));
    }

    private static EventTaskClassificationResult EmptyResult(string? revision)
        => new(
            revision ?? string.Empty,
            new ReadOnlyDictionary<string, TaskEventMetadataDto>(
                new SortedDictionary<string, TaskEventMetadataDto>(IdComparer)));

    private static SortedDictionary<string, HashSet<string>> NormalizeGraph(IEnumerable<EventTaskGraphNode> tasks)
    {
        var graph = new SortedDictionary<string, HashSet<string>>(IdComparer);
        foreach (var node in tasks
                     .Where(node => node is not null && !string.IsNullOrWhiteSpace(node.TaskId))
                     .OrderBy(node => node.TaskId.Trim(), StringComparer.Ordinal))
        {
            var taskId = node.TaskId.Trim();
            if (!graph.TryGetValue(taskId, out var prerequisites))
            {
                prerequisites = new HashSet<string>(IdComparer);
                graph.Add(taskId, prerequisites);
            }

            foreach (var prerequisiteId in node.PrerequisiteTaskIds ?? [])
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
        IReadOnlyDictionary<string, HashSet<string>> prerequisitesByTaskId)
    {
        var mutable = new Dictionary<string, HashSet<string>>(IdComparer);
        foreach (var (taskId, prerequisiteIds) in prerequisitesByTaskId)
        {
            foreach (var prerequisiteId in prerequisiteIds)
            {
                if (!mutable.TryGetValue(prerequisiteId, out var dependents))
                {
                    dependents = new HashSet<string>(IdComparer);
                    mutable.Add(prerequisiteId, dependents);
                }

                dependents.Add(taskId);
            }
        }

        return mutable.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<string>)pair.Value.OrderBy(id => id, IdComparer).ToArray(),
            IdComparer);
    }

    private static HashSet<string> BuildDescendantClosure(
        string gateTaskId,
        IReadOnlyDictionary<string, IReadOnlyList<string>> dependentsByTaskId)
    {
        var closure = new HashSet<string>(IdComparer);
        var pending = new Stack<string>();
        pending.Push(gateTaskId);

        while (pending.Count > 0)
        {
            var taskId = pending.Pop();
            if (!closure.Add(taskId) || !dependentsByTaskId.TryGetValue(taskId, out var dependents))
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
        var firstGateByTaskId = new Dictionary<string, int>(IdComparer);

        for (var gateIndex = 0; gateIndex < closures.Count; gateIndex++)
        {
            foreach (var taskId in closures[gateIndex].OrderBy(id => id, IdComparer))
            {
                if (firstGateByTaskId.TryGetValue(taskId, out var otherGateIndex))
                {
                    sets.Union(gateIndex, otherGateIndex);
                }
                else
                {
                    firstGateByTaskId.Add(taskId, gateIndex);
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
        IReadOnlySet<string> componentTaskIds,
        IReadOnlyList<string> componentGateIds,
        IReadOnlyDictionary<string, HashSet<string>> gates,
        IReadOnlyList<EventTaskCategoryHint> hints)
    {
        var explicitCategories = CollectHintCategories(
            hints,
            componentTaskIds,
            hint => hint.Source == EventTaskCategoryHintSource.Explicit);
        if (explicitCategories.Count > 0)
        {
            return SortCategories(explicitCategories);
        }

        var nonGeneralLegacyCategories = CollectHintCategories(
            hints,
            componentTaskIds,
            hint => hint.Source == EventTaskCategoryHintSource.Legacy
                && !string.Equals(hint.Category, EventTaskCategoryTokens.General, StringComparison.OrdinalIgnoreCase));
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
            componentTaskIds,
            hint => hint.Source == EventTaskCategoryHintSource.Legacy
                && string.Equals(hint.Category, EventTaskCategoryTokens.General, StringComparison.OrdinalIgnoreCase));

        return legacyGeneralCategories.Count > 0
            ? SortCategories(legacyGeneralCategories)
            : [EventTaskCategoryTokens.General];
    }

    private static HashSet<string> CollectHintCategories(
        IEnumerable<EventTaskCategoryHint> hints,
        IReadOnlySet<string> componentTaskIds,
        Func<EventTaskCategoryHint, bool> predicate)
    {
        var categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hint in hints)
        {
            if (componentTaskIds.Contains(hint.TaskId) && predicate(hint))
            {
                categories.Add(hint.Category);
            }
        }

        return categories;
    }

    private static IReadOnlyList<string> SortCategories(IEnumerable<string> categories)
        => categories.OrderBy(category => category, StringComparer.OrdinalIgnoreCase).ToArray();

    private static SortedDictionary<string, HashSet<string>> NormalizeGates(
        IEnumerable<EventTaskGateDefinition> gates)
    {
        var normalized = new SortedDictionary<string, HashSet<string>>(IdComparer);
        MergeGates(normalized, gates);
        return normalized;
    }

    private static SortedDictionary<string, HashSet<string>> CloneGates(
        IReadOnlyDictionary<string, HashSet<string>> gates)
    {
        var clone = new SortedDictionary<string, HashSet<string>>(IdComparer);
        foreach (var (taskId, categories) in gates)
        {
            clone.Add(taskId, new HashSet<string>(categories, StringComparer.OrdinalIgnoreCase));
        }

        return clone;
    }

    private static void MergeGates(
        IDictionary<string, HashSet<string>> destination,
        IEnumerable<EventTaskGateDefinition> gates)
    {
        foreach (var gate in gates
                     .Where(gate => gate is not null && !string.IsNullOrWhiteSpace(gate.TaskId))
                     .OrderBy(gate => gate.TaskId.Trim(), StringComparer.Ordinal))
        {
            var taskId = gate.TaskId.Trim();
            var categories = EnsureGate(destination, taskId);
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

    private static HashSet<string> EnsureGate(IDictionary<string, HashSet<string>> gates, string taskId)
    {
        if (!gates.TryGetValue(taskId, out var categories))
        {
            categories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            gates.Add(taskId, categories);
        }

        return categories;
    }

    private static IReadOnlyList<EventTaskCategoryHint> NormalizeHints(
        IEnumerable<EventTaskCategoryHint> hints)
    {
        var normalized = new List<EventTaskCategoryHint>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var hint in hints
                     .Where(hint => hint is not null && !string.IsNullOrWhiteSpace(hint.TaskId))
                     .OrderBy(hint => hint.TaskId.Trim(), StringComparer.Ordinal)
                     .ThenBy(hint => hint.Source)
                     .ThenBy(hint => hint.Category, StringComparer.OrdinalIgnoreCase))
        {
            var category = NormalizeCategory(hint.Category);
            if (category is null)
            {
                continue;
            }

            var taskId = hint.TaskId.Trim();
            var dedupeKey = $"{taskId.ToUpperInvariant()}\u001f{(int)hint.Source}\u001f{category.ToUpperInvariant()}";
            if (seen.Add(dedupeKey))
            {
                normalized.Add(new EventTaskCategoryHint(taskId, category, hint.Source));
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
            "general" or "misc" or "miscellaneous" => EventTaskCategoryTokens.General,
            "christmas" or "xmas" => EventTaskCategoryTokens.Christmas,
            "halloween" => EventTaskCategoryTokens.Halloween,
            "mortar" or "mortarstrike" or "mortarstrikes" => EventTaskCategoryTokens.MortarStrikes,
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
