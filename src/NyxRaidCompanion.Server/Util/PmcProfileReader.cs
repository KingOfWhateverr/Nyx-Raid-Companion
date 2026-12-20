using System.Collections;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Skills;

namespace NyxRaidCompanion.Server.Util;

// Shared only by the sequential snapshot factories for one request. Cache hits skip reflection.
internal sealed class SelectedPmcProfileResult((string ProfileId, object? PmcData) resolved)
{
    private TaskStatusProfileDto? _profile;
    private TaskStatusProfileDto? _profileWithoutExperience;
    private IReadOnlyDictionary<string, int>? _skillXp;

    internal string ProfileId => resolved.ProfileId;
    internal object? PmcData => resolved.PmcData;
    internal TaskStatusProfileDto Profile => _profile ??= PmcProfileReader.BuildProfile(ProfileId, PmcData);
    internal TaskStatusProfileDto ProfileWithoutExperience => _profileWithoutExperience ??= Profile with { Experience = 0 };
    internal IReadOnlyDictionary<string, int> SkillXp => _skillXp ??= PmcProfileReader.ExtractSkillXp(PmcData);
    internal ParsedPmcInventory? ParsedInventory { get; private set; }

    internal ParsedPmcInventory GetInventory()
        => ParsedInventory ??= PmcProfileReader.ReadInventory(PmcData);
}

internal sealed record ParsedInventoryItem(
    string Id,
    string TemplateId,
    string? ParentId,
    string? SlotId,
    long StackCount,
    bool FoundInRaid,
    object? Upd);

internal sealed record ParsedPmcInventory(
    string? EquipmentRootId,
    string? TaskRaidRootId,
    string? TaskStashRootId,
    List<ParsedInventoryItem> Items,
    Dictionary<string, ParsedInventoryItem> ItemsById,
    Dictionary<string, List<ParsedInventoryItem>> ChildrenByParentId)
{
    internal bool HasRootMetadata { get; init; }
    internal string? StashRootId { get; init; }
    internal string? SortingTableRootId { get; init; }
    internal IReadOnlySet<string>? HideoutStashRootIds { get; init; }

    internal InventoryLocation GetGeneralLocation(ParsedInventoryItem item)
    {
        if (IsExcluded(item.Id) || (item.ParentId is { } directParent && IsExcluded(directParent)))
        {
            return InventoryLocation.Excluded;
        }

        // The standalone stack counter and synthetic test fixtures can accept flat item lists without explicit root IDs.
        if (!HasRootMetadata)
        {
            HashSet<string>? flatVisited = null;
            var cursor = item;
            while (cursor.ParentId is { } pid)
            {
                if (IsExcluded(pid))
                {
                    return InventoryLocation.Excluded;
                }

                flatVisited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!flatVisited.Add(pid))
                {
                    return InventoryLocation.Excluded;
                }

                if (!ItemsById.TryGetValue(pid, out var nextParent))
                {
                    break;
                }

                cursor = nextParent;
                if (IsExcluded(cursor.Id))
                {
                    return InventoryLocation.Excluded;
                }
            }

            return InventoryLocation.Stash;
        }

        HashSet<string>? visited = null;
        var current = item;
        while (!IsExcluded(current.Id) && current.ParentId is { } parentId && !IsExcluded(parentId))
        {
            if (Matches(parentId, EquipmentRootId))
            {
                return Matches(current.SlotId, "SecuredContainer")
                    ? InventoryLocation.SecuredContainer
                    : InventoryLocation.Carried;
            }

            if (Matches(parentId, StashRootId) || Matches(parentId, SortingTableRootId))
            {
                return InventoryLocation.Stash;
            }

            visited ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!visited.Add(parentId) || !ItemsById.TryGetValue(parentId, out var parent))
            {
                break;
            }

            current = parent;
        }

        return InventoryLocation.Excluded;
    }

    private bool IsExcluded(string id)
        => Matches(id, TaskRaidRootId) || Matches(id, TaskStashRootId) || HideoutStashRootIds?.Contains(id) == true;

    private static bool Matches(string? id, string? root)
        => root is not null && string.Equals(id, root, StringComparison.OrdinalIgnoreCase);
}

internal enum InventoryLocation
{
    Excluded,
    Stash,
    Carried,
    SecuredContainer
}

internal static class PmcProfileReader
{
    internal static TaskStatusProfileDto BuildProfile(string profileId, object? pmc)
    {
        var info = ProfileValueReader.GetObject(pmc, "Info");
        return new TaskStatusProfileDto(
            profileId ?? string.Empty,
            ProfileValueReader.GetString(info, "Nickname") ?? string.Empty,
            ProfileValueReader.GetString(info, "Side") ?? string.Empty,
            ProfileValueReader.GetInt(info, "Level"),
            Math.Max(0L, ProfileValueReader.GetLong(info, "Experience")));
    }

    internal static IEnumerable<object> GetInventoryItems(object? pmc)
        => EnumerateItems(ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Inventory"), "Items"));

    private static IEnumerable<object> EnumerateItems(object? items)
        => items is IEnumerable enumerable ? enumerable.Cast<object>() : [];

    internal static string GetTemplateId(object? item)
        => ProfileValueReader.GetString(item, "Template", "_tpl", "Tpl")?.Trim() ?? string.Empty;

    internal static (long Count, bool FoundInRaid) ReadStack(object? upd)
        => (Math.Max(1L, ProfileValueReader.GetLong(upd, "StackObjectsCount")),
            ProfileValueReader.GetBool(upd, "SpawnedInSession"));

    internal static ParsedPmcInventory ReadInventory(object? pmc, IEnumerable<object?>? items = null)
    {
        var inventory = ProfileValueReader.GetObject(pmc, "Inventory");
        return inventory is null
            ? MaterializeInventoryItems(null)
            : MaterializeInventoryItems(items ?? ProfileValueReader.GetObject(inventory, "Items"), inventory);
    }

    internal static ParsedPmcInventory MaterializeInventoryItems(object? inventoryItems, object? inventory = null)
    {
        var rawItems = EnumerateItems(inventoryItems);
        var capacity = rawItems.TryGetNonEnumeratedCount(out var count) ? count : 0;
        var allItems = new List<ParsedInventoryItem>(capacity);
        var itemsById = new Dictionary<string, ParsedInventoryItem>(capacity, StringComparer.OrdinalIgnoreCase);
        var childrenByParentId = new Dictionary<string, List<ParsedInventoryItem>>(StringComparer.OrdinalIgnoreCase);

        foreach (var itemObj in rawItems)
        {
            if (itemObj is null)
            {
                continue;
            }

            var id = NormalizeToken(ProfileValueReader.GetString(itemObj, "Id", "_id")) ?? string.Empty;
            var templateId = GetTemplateId(itemObj);
            var parentId = NormalizeToken(ProfileValueReader.GetString(itemObj, "ParentId"));
            var slotId = NormalizeToken(ProfileValueReader.GetString(itemObj, "SlotId"));

            var upd = ProfileValueReader.GetObject(itemObj, "Upd");
            var (stack, foundInRaid) = ReadStack(upd);
            var entry = new ParsedInventoryItem(id, templateId, parentId, slotId, stack, foundInRaid, upd);
            allItems.Add(entry);

            if (!string.IsNullOrEmpty(id))
            {
                itemsById.TryAdd(id, entry);
            }

            if (!string.IsNullOrEmpty(parentId))
            {
                if (!childrenByParentId.TryGetValue(parentId, out var children))
                {
                    children = new List<ParsedInventoryItem>(4);
                    childrenByParentId[parentId] = children;
                }

                children.Add(entry);
            }
        }

        HashSet<string>? hideoutStashRoots = null;
        var areaStashes = ProfileValueReader.GetObject(inventory, "HideoutAreaStashes");
        foreach (var (_, value) in ProfileValueReader.EnumerateKeyValuePairs(areaStashes))
        {
            if (NormalizeToken(value?.ToString()) is { } rootId)
            {
                hideoutStashRoots ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                hideoutStashRoots.Add(rootId);
            }
        }

        var equipmentRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "Equipment"));
        var taskRaidRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestRaidItems"));
        var taskStashRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "QuestStashItems"));
        var stashRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "Stash"));
        var sortingTableRootId = NormalizeToken(ProfileValueReader.GetString(inventory, "SortingTable"));

        return new ParsedPmcInventory(
            equipmentRootId,
            taskRaidRootId,
            taskStashRootId,
            allItems, itemsById, childrenByParentId)
        {
            HasRootMetadata = stashRootId is not null || sortingTableRootId is not null || equipmentRootId is not null,
            StashRootId = stashRootId,
            SortingTableRootId = sortingTableRootId,
            HideoutStashRootIds = hideoutStashRoots
        };
    }

    private static string? NormalizeToken(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static (
        IReadOnlyDictionary<string, int> LoyaltyById,
        IReadOnlyDictionary<string, double> StandingById) ExtractTraderProgress(object? pmc)
    {
        var loyaltyById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var standingById = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var traders = ProfileValueReader.GetObject(pmc, "TradersInfo");
        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(traders))
        {
            if (string.IsNullOrWhiteSpace(entry.Key))
            {
                continue;
            }

            var traderId = entry.Key.Trim();
            loyaltyById[traderId] = ProfileValueReader.TryGetInt(
                entry.Value,
                "LoyaltyLevel",
                "loyaltyLevel",
                "loyalty_level") ?? 0;
            standingById[traderId] = ProfileValueReader.TryGetDouble(entry.Value, "Standing", "standing") ?? 0d;
        }

        return (loyaltyById, standingById);
    }

    internal static IReadOnlyDictionary<string, int> ExtractSkillXp(object? pmc)
    {
        var skillXpById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var common = ProfileValueReader.GetObject(ProfileValueReader.GetObject(pmc, "Skills"), "Common");
        if (common is not IEnumerable enumerable)
        {
            return skillXpById;
        }

        foreach (var skill in enumerable)
        {
            var id = ProfileValueReader.GetString(skill, "Id", "Name");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var progress = ProfileValueReader.TryGetDouble(skill, "Progress") ?? 0d;
            skillXpById[id.Trim()] = SkillProgressMath.WholeXp(progress);
        }

        return skillXpById;
    }

    internal static IReadOnlyList<TaskStatusTraderInfoDto> ExtractTraderInfos(object? pmcData)
    {
        var tradersInfo = ProfileValueReader.GetObject(pmcData, "TradersInfo");
        var results = new List<TaskStatusTraderInfoDto>();

        foreach (var entry in ProfileValueReader.EnumerateKeyValuePairs(tradersInfo))
        {
            if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value is null)
            {
                continue;
            }

            results.Add(new TaskStatusTraderInfoDto(
                TraderId: entry.Key,
                LoyaltyLevel: ProfileValueReader.GetInt(entry.Value, "LoyaltyLevel"),
                SalesSum: ProfileValueReader.GetDouble(entry.Value, "SalesSum"),
                Standing: ProfileValueReader.GetDouble(entry.Value, "Standing"),
                NextResupply: ProfileValueReader.GetLong(entry.Value, "NextResupply"),
                Unlocked: ProfileValueReader.GetBool(entry.Value, "Unlocked"),
                Disabled: ProfileValueReader.GetBool(entry.Value, "Disabled")));
        }

        return results
            .OrderBy(x => x.TraderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    internal static Dictionary<string, int> ExtractTaskConditionCounters(object? pmc)
        => ExtractTaskConditionCounters(pmc, static value => Math.Max(0, ExtractCounterValue(value)));

    internal static Dictionary<string, double> ExtractTaskConditionCounters(
        object? pmc, IReadOnlySet<string>? filterIds = null)
        => ExtractTaskConditionCounters(pmc, static value =>
        {
            var count = ExtractCounterDouble(value);
            return double.IsFinite(count) && count >= 0 ? count : 0d;
        }, filterIds);

    private static Dictionary<string, T> ExtractTaskConditionCounters<T>(
        object? pmc,
        Func<object?, T> readCount,
        IReadOnlySet<string>? filterIds = null)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (filterIds is { Count: 0 })
        {
            return result;
        }

        var counters = ProfileValueReader.GetObject(pmc, "TaskConditionCounters");
        foreach (var (key, value) in ProfileValueReader.EnumerateKeyValuePairs(counters))
        {
            var id = key.Trim();
            if (filterIds is null || filterIds.Contains(id))
            {
                result[id] = readCount(value);
            }
        }

        return result;
    }

    private static int ExtractCounterValue(object? value)
    {
        if (value is null)
        {
            return 0;
        }

        return value switch
        {
            int i => i,
            long l => (int)l,
            double d => (int)d,
            float f => (int)f,
            decimal m => (int)m,
            _ => ProfileValueReader.TryGetInt(value, "value", "Value", "count", "Count") ?? 0,
        };
    }

    private static double ExtractCounterDouble(object? value)
    {
        if (value is null)
        {
            return 0d;
        }

        return value switch
        {
            double d => d,
            float f => f,
            int i => i,
            long l => l,
            decimal m => (double)m,
            _ => ProfileValueReader.TryGetDouble(value, "value", "Value", "count", "Count") ?? 0d,
        };
    }
}
