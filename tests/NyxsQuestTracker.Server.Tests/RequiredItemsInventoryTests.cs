using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Items;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class RequiredItemsInventoryTests
{
    [Fact]
    public void InventoryCounterPreservesStacksAndQualifiersForRelevantTemplatesOnly()
    {
        var inventory = new object[]
        {
            Item("wanted", 4, foundInRaid: true, dogtagLevel: 25, durability: 40, maxDurability: 80, isEncoded: true),
            Item("wanted", 2, foundInRaid: false, dogtagLevel: 25, durability: 40, maxDurability: 80, isEncoded: true),
            Item("other", 99, foundInRaid: true),
            new TestInventoryItem { Tpl = "single" },
        };
        var relevant = new HashSet<string>(["wanted", "single"], StringComparer.OrdinalIgnoreCase);

        var stacks = new ProfileInventoryCounter().CountRelevantItems(inventory, relevant);

        Assert.Equal(3, stacks.Count);
        var wanted = stacks.Where(static stack => stack.TemplateId == "wanted").ToArray();
        Assert.Equal(6, wanted.Sum(static stack => stack.Count));
        Assert.Equal(4, wanted.Where(static stack => stack.FoundInRaid).Sum(static stack => stack.Count));
        Assert.All(wanted, static stack =>
        {
            Assert.Equal(25, stack.DogtagLevel);
            Assert.Equal(50d, stack.DurabilityPercent);
            Assert.True(stack.IsEncoded);
        });
        var single = Assert.Single(stacks, static stack => stack.TemplateId == "single");
        Assert.Equal(1, single.Count);
        Assert.False(single.FoundInRaid);
        Assert.Null(single.DogtagLevel);
        Assert.Null(single.DurabilityPercent);
        Assert.Null(single.IsEncoded);
        Assert.DoesNotContain(stacks, static stack => stack.TemplateId == "other");
    }

    [Fact]
    public void RelevantTemplateExtractionTraversesChildrenAndExcludesQuestItems()
    {
        var nested = Objective(
            "nested",
            [Requirement("tracked", isQuestItem: false), Requirement("quest-item", isQuestItem: true)]);
        var root = Objective("root", null, [nested]);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ProfileRequiredItemInventorySnapshotProvider.AddRelevantTemplateIds([root], result);

        Assert.Equal(["tracked"], result.OrderBy(static value => value, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void RelevantTemplateExtractionIncludesPlayerFacingHideoutItems()
    {
        using var document = JsonDocument.Parse("""{"templateId":"hideout-item"}""");
        var definitions = new[]
        {
            new HideoutAreaDefinition(1, 1, new Dictionary<int, HideoutStageDefinition>
            {
                [1] = new(1, [new HideoutRequirementRaw("Item", document.RootElement.Clone())])
            }),
            new HideoutAreaDefinition(2, 1, new Dictionary<int, HideoutStageDefinition>
            {
                [1] = new(1, [new HideoutRequirementRaw("Item", document.RootElement.Clone())])
            }, ParentAreaId: "parent")
        };
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        ProfileRequiredItemInventorySnapshotProvider.AddHideoutTemplateIds(definitions, result);

        Assert.Equal(["hideout-item"], result);
    }

    [Fact]
    public void ItemsVersionIsStableAcrossInputOrderingAndChangesWithCounts()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
        var firstStacks = new List<RequiredItemInventoryStackDto>
        {
            new("b", 2, true, DogtagLevel: 25),
            new("a", 3, false, DurabilityPercent: 50),
        };
        var reversedStacks = new List<RequiredItemInventoryStackDto>
        {
            new("a", 3, false, DurabilityPercent: 50),
            new("b", 2, true, DogtagLevel: 25),
        };

        var first = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["b", "a"],
            firstStacks);
        var reordered = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["a", "b"],
            reversedStacks);
        reversedStacks[1] = new("b", 3, true, DogtagLevel: 25);
        var changed = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(
            profile,
            "index",
            ["a", "b"],
            reversedStacks);

        Assert.Equal(first, reordered);
        Assert.NotEqual(first, changed);
    }

    [Fact]
    public void ItemsVersionInvalidatesWhenLoadoutOrQuestPouchChangesAndIsOrderIndependent()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
        var stacks = new RequiredItemInventoryStackDto[] { new("owned", 1, false) };

        var loadoutA = new PmcLoadoutSnapshotDto(
            EquippedWeapons:
            [
                new EquippedWeaponSnapshotDto(
                    "FirstPrimaryWeapon",
                    "wpn-1",
                    "AK-74N",
                    [new LoadoutItemRefDto("mod-b", "Mod B"), new LoadoutItemRefDto("mod-a", "Mod A")]),
                new EquippedWeaponSnapshotDto(
                    "Holster",
                    "wpn-2",
                    "PM",
                    []),
            ],
            EquippedGear:
            [
                new LoadoutItemRefDto("helm-1", "Helmet", "Headwear"),
                new LoadoutItemRefDto("nvg-1", "NVG", "mod_nvg"),
            ],
            CarriedItems:
            [
                new CarriedLoadoutItemDto("med-1", "Salewa", 2, 1, 1),
                new CarriedLoadoutItemDto("ammo-1", "5.45 BT", 30, 0, 30),
            ],
            QuestRaidItems:
            [
                new QuestInventoryItemDto("qr-1", "q-tpl-1", "Pocket Watch"),
            ],
            QuestStashItems:
            [
                new QuestInventoryItemDto("qs-1", "q-tpl-2", "Secure Folder"),
            ]);

        var loadoutReordered = new PmcLoadoutSnapshotDto(
            EquippedWeapons: [loadoutA.EquippedWeapons[1], loadoutA.EquippedWeapons[0] with { AttachedMods = [loadoutA.EquippedWeapons[0].AttachedMods[1], loadoutA.EquippedWeapons[0].AttachedMods[0]] }],
            EquippedGear: [loadoutA.EquippedGear[1], loadoutA.EquippedGear[0]],
            CarriedItems: [loadoutA.CarriedItems[1], loadoutA.CarriedItems[0]],
            QuestRaidItems: loadoutA.QuestRaidItems,
            QuestStashItems: loadoutA.QuestStashItems);

        var versionA = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, loadoutA);
        var versionReordered = ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, loadoutReordered);
        Assert.Equal(versionA, versionReordered);

        var weaponChanged = loadoutA with
        {
            EquippedWeapons =
            [
                loadoutA.EquippedWeapons[0] with { TemplateId = "wpn-3", Label = "M4A1" },
                loadoutA.EquippedWeapons[1],
            ],
        };
        var weaponModChanged = loadoutA with
        {
            EquippedWeapons =
            [
                loadoutA.EquippedWeapons[0] with { AttachedMods = [new LoadoutItemRefDto("mod-a", "Mod A")] },
                loadoutA.EquippedWeapons[1],
            ],
        };
        var gearChanged = loadoutA with { EquippedGear = [new LoadoutItemRefDto("helm-1", "Helmet", "Headwear")] };
        var carriedChanged = loadoutA with { CarriedItems = [new CarriedLoadoutItemDto("med-1", "Salewa", 2, 2, 1), loadoutA.CarriedItems[1]] };
        var carriedSecuredChanged = loadoutA with { CarriedItems = [new CarriedLoadoutItemDto("med-1", "Salewa", 2, 1, 2), loadoutA.CarriedItems[1]] };
        var questRaidChanged = loadoutA with { QuestRaidItems = [] };
        var questStashChanged = loadoutA with { QuestStashItems = [] };

        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, weaponModChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, gearChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, carriedSecuredChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, questRaidChanged));
        Assert.NotEqual(versionA, ProfileRequiredItemInventorySnapshotProvider.ComputeItemsVersion(profile, "index", ["owned"], stacks, null, questStashChanged));
    }

    [Fact]
    public void FullAndUnchangedSnapshotsShareVersionIdentityButOnlyFullCarriesCounts()
    {
        var profile = new QuestStatusProfileDto("profile", "PMC", "Usec", 42);
        var version = new RequiredItemInventoryVersionResponseDto(
            "1",
            "index",
            "items-version",
            DateTimeOffset.UnixEpoch.ToString("O"),
            profile,
            2);
        var prepared = new ProfileRequiredItemInventorySnapshotProvider.PreparedRequiredItemInventorySnapshot(
            version,
            new RequiredItemInventoryStackDto[]
            {
                new("owned", 3, true, DogtagLevel: 50, DurabilityPercent: 75, IsEncoded: true),
            });

        var full = ProfileRequiredItemInventorySnapshotProvider.Build(prepared);
        var unchanged = ProfileRequiredItemInventorySnapshotProvider.BuildUnchanged(version);

        var count = Assert.Single(full.Items);
        Assert.Equal("owned", count.TemplateId);
        Assert.Equal(3, count.Count);
        Assert.True(count.FoundInRaid);
        Assert.Equal(50, count.DogtagLevel);
        Assert.Equal(75d, count.DurabilityPercent);
        Assert.True(count.IsEncoded);
        Assert.Equal(version.ItemsVersion, full.ItemsVersion);
        Assert.Equal(version.ItemsVersion, unchanged.ItemsVersion);
        Assert.True(unchanged.Unchanged);
        Assert.Equal(version.TrackedTemplateCount, unchanged.TrackedTemplateCount);
    }

    private static TestInventoryItem Item(
        string templateId,
        int stack,
        bool foundInRaid,
        int? dogtagLevel = null,
        double? durability = null,
        double? maxDurability = null,
        bool? isEncoded = null)
        => new()
        {
            Tpl = templateId,
            Upd = new TestInventoryUpdate
            {
                StackObjectsCount = stack,
                SpawnedInSession = foundInRaid,
                Dogtag = dogtagLevel.HasValue ? new TestDogtag { Level = dogtagLevel.Value } : null,
                Repairable = durability.HasValue && maxDurability.HasValue
                    ? new TestRepairable { Durability = durability.Value, MaxDurability = maxDurability.Value }
                    : null,
                RecodableComponent = isEncoded.HasValue
                    ? new TestRecodableComponent { IsEncoded = isEncoded.Value }
                    : null,
            },
        };

    private static QuestItemRequirementDto Requirement(string templateId, bool isQuestItem)
        => new([templateId], [templateId], 1, false, "Exact", isQuestItem);

    private static QuestConditionNodeDto Objective(
        string id,
        IReadOnlyList<QuestItemRequirementDto>? requirements,
        List<QuestConditionNodeDto>? children = null)
        => new(
            ObjectiveId: id,
            ConditionId: id,
            RootConditionId: id,
            QuestId: "quest",
            Map: null,
            QuestType: "HandoverItem",
            TargetQuestId: null,
            ConditionText: null,
            RequiredCount: null,
            RequiredItems: requirements,
            CompletionState: "Success",
            ConditionIndex: null,
            ParentId: null,
            VisibilityConditionTargets: [],
            Children: children ?? []);

    private sealed class TestInventoryItem
    {
        public string Tpl { get; init; } = string.Empty;

        public TestInventoryUpdate? Upd { get; init; }
    }

    private sealed class TestInventoryUpdate
    {
        public int StackObjectsCount { get; init; }

        public bool SpawnedInSession { get; init; }

        public TestDogtag? Dogtag { get; init; }

        public TestRepairable? Repairable { get; init; }

        public TestRecodableComponent? RecodableComponent { get; init; }
    }

    private sealed class TestDogtag
    {
        public int Level { get; init; }
    }

    private sealed class TestRepairable
    {
        public double Durability { get; init; }

        public double MaxDurability { get; init; }
    }

    private sealed class TestRecodableComponent
    {
        public bool IsEncoded { get; init; }
    }
}
