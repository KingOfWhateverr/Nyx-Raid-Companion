using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;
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
    public void ItemsRendererUsesCompactToggleFiltersAndRendersCollectorItemsNormally()
    {
        var rows = new List<Row>
        {
            RowFor(
                CollectorItemsFilter.CollectorQuestId,
                "Collector",
                "collector-item",
                "Antique axe",
                foundInRaid: true),
            RowFor("ordinary-quest", "Debut", "ordinary-item", "MP-133 shotgun", foundInRaid: false),
        };
        var html = new StringBuilder();

        QuestBoardItemsViewRenderer.Render(html, rows);
        var rendered = html.ToString();

        Assert.Contains("<span class=\"qbItemsFilterTitle\">Filters</span>", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsSort\"", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsSourceQuests\" type=\"checkbox\" checked", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsSourceHideout\" type=\"checkbox\" checked", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain(">Sources<", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsScope\" type=\"checkbox\"", rendered, StringComparison.Ordinal);
        Assert.Contains("<span>Collector (1)</span>", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsFirFilter\" type=\"checkbox\"", rendered, StringComparison.Ordinal);
        Assert.Contains("<span>Found in raid</span>", rendered, StringComparison.Ordinal);
        Assert.Contains("id=\"qbItemsNeededOnly\" type=\"checkbox\"", rendered, StringComparison.Ordinal);
        Assert.Contains("<span>Hide completed</span>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"qbItemsSearch\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"qbItemsSync\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbItemsSummary", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Track quest hand-ins", rendered, StringComparison.Ordinal);
        Assert.Contains("Antique axe", rendered, StringComparison.Ordinal);
        Assert.Contains("MP-133 shotgun", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-template-ids=\"collector-item\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-item-group=\"collector\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbCollectorGroup", rendered, StringComparison.Ordinal);
        Assert.Contains("role=\"listbox\"", rendered, StringComparison.Ordinal);
        Assert.Contains("role=\"option\" tabindex=\"0\" aria-selected=\"true\"", rendered, StringComparison.Ordinal);
        Assert.Contains("role=\"option\" tabindex=\"-1\" aria-selected=\"false\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("role=\"button\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-items-total", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-items-visible-count", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsRendererSeparatesCurrencyAndAddsHideoutRequirements()
    {
        var rows = new List<Row>
        {
            RowFor("money", "Buyout", "5449016a4bdc2d6f028b456f", "Roubles", foundInRaid: false, quantity: 1000),
            RowFor("ordinary", "Debut", "ordinary-item", "MP-133 shotgun", foundInRaid: false),
        };
        var hideout = new HideoutProgressResponseDto(
            "1",
            "hideout",
            DateTimeOffset.UnixEpoch.ToString("O"),
            new QuestStatusProfileDto("profile", "PMC", "Usec", 1),
            [new HideoutAreaProgressDto(
                4,
                "Security",
                0,
                1,
                0,
                false,
                string.Empty,
                null,
                [new HideoutNextStageDto(
                    1,
                    string.Empty,
                    [
                        new HideoutRequirementDto("Item", "Bolts", 2, 0, false, false, "hideout-item"),
                        new HideoutRequirementDto("Item", "Roubles", 2000, 0, false, false, "5449016a4bdc2d6f028b456f"),
                    ])])]);
        var html = new StringBuilder();

        QuestBoardItemsViewRenderer.Render(html, rows, hideout);
        var rendered = html.ToString();

        Assert.Contains("data-qb-items-category=\"currency\"><h3>Currency</h3>", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-items-category=\"items\"><h3>Items</h3>", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-source=\"hideout\" data-qb-item-fir=\"0\" data-qb-item-soon=\"1\"", rendered, StringComparison.Ordinal);
        Assert.Contains("Security Level 1", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-template-ids=\"hideout-item\"", rendered, StringComparison.Ordinal);
        Assert.Equal(
            2,
            rendered.Split(
                "data-qb-item-template-ids=\"5449016a4bdc2d6f028b456f\"",
                StringSplitOptions.None).Length - 1);
        Assert.Contains("Buyout", rendered, StringComparison.Ordinal);
        Assert.Contains("Security Level 1", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsRendererGroupsFirAndStandardRequirementsForTheSameItem()
    {
        var rows = new List<Row>
        {
            RowFor("fir-quest", "FiR use", "shared-item", "Shared item", foundInRaid: true),
            RowFor("standard-quest", "Standard use", "shared-item", "Shared item", foundInRaid: false),
        };
        var html = new StringBuilder();

        QuestBoardItemsViewRenderer.Render(html, rows);
        var rendered = html.ToString();

        Assert.Equal(2, rendered.Split("data-qb-item-template-ids=\"shared-item\"", StringSplitOptions.None).Length - 1);
        Assert.Contains("FiR use", rendered, StringComparison.Ordinal);
        Assert.Contains("Standard use", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-fir=\"1\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-fir=\"0\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-fir-indicator", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsRendererEmbedsObjectiveQuantitiesAndRequirementQualifiers()
    {
        var rows = new List<Row>
        {
            RowFor(
                "qualified-quest",
                "Qualified hand-in",
                "qualified-item",
                "Qualified item",
                foundInRaid: true,
                quantity: 3,
                dogtagLevel: 25,
                minDurability: 50,
                maxDurability: 75,
                isEncoded: true),
        };
        var html = new StringBuilder();

        QuestBoardItemsViewRenderer.Render(html, rows);
        var rendered = html.ToString();

        Assert.Contains("data-qb-item-dogtag-level=\"25\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-min-durability=\"50\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-max-durability=\"75\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-encoded=\"1\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-objective-id=\"objective-qualified-quest\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-objective-type=\"HandoverItem\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-quantity=\"3\"", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-usage-outstanding", rendered, StringComparison.Ordinal);
        Assert.Contains("<th>Item requirements</th>", rendered, StringComparison.Ordinal);
        Assert.Contains("<table class=\"qbItemSubTable qbItemsUsageTable\">", rendered, StringComparison.Ordinal);
        Assert.Contains(".qbItemsUsageTable > tbody > tr > td { display: table-cell; }", QuestBoardItemsProgressCss.Value, StringComparison.Ordinal);
        Assert.Contains(".qbItemsUsageTable .qbItemCol-qty { width: 12%; }", QuestBoardChromeCss.Value, StringComparison.Ordinal);
        Assert.Contains(">Dogtag level 25+; Durability 50–75%; Encoded</td>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbItemsChip is-qualified", rendered, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-fir-indicator title=\"Found in raid requirement remains\"", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Found in raid required", rendered, StringComparison.Ordinal);
        Assert.Contains(">Total Remaining</span>", rendered, StringComparison.Ordinal);
        Assert.Contains(">Total in stash</span>", rendered, StringComparison.Ordinal);
        Assert.Contains(">Needed soon</span>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Total handed in already", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("<th>Handed In</th>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-item-objective-progress", rendered, StringComparison.Ordinal);
        Assert.Contains("qbQuestStatusBadge qbQuestStatusLabel", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("qbItemsDetailInventoryBar", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-item-inventory-hint", rendered, StringComparison.Ordinal);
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

    [Fact]
    public void ItemsClientContractPollsVersionedInventoryAndUpdatesWorkspaceMetrics()
    {
        var script = QuestBoardLiveStateScript.Value;

        Assert.Contains("root+'/api/items'", script, StringComparison.Ordinal);
        Assert.Contains("knownItemsVersion", script, StringComparison.Ordinal);
        Assert.Contains("scope()==='collector'", script, StringComparison.Ordinal);
        Assert.Contains("scopeEl&&scopeEl.checked", script, StringComparison.Ordinal);
        Assert.Contains("firEl?firEl.checked:false", script, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-collector", script, StringComparison.Ordinal);
        Assert.Contains("qbItemsSourceQuests", script, StringComparison.Ordinal);
        Assert.Contains("qbItemsSourceHideout", script, StringComparison.Ordinal);
        Assert.Contains("current.depth>2", script, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-items-total", script, StringComparison.Ordinal);
        Assert.Contains("baseKey+'|fir'", script, StringComparison.Ordinal);
        Assert.Contains("baseKey+'|standard'", script, StringComparison.Ordinal);
        Assert.Contains("if(changed&&!changed.checked&&other&&!other.checked)other.checked=true", script, StringComparison.Ordinal);
        Assert.Contains("ensureQuestSourceForCollector();", script, StringComparison.Ordinal);
        Assert.Contains("if(!scopeEl||!scopeEl.checked||!questsSourceEl||questsSourceEl.checked) return", script, StringComparison.Ordinal);
        Assert.Contains("if(hideoutSourceEl&&hideoutSourceEl.checked) hideoutSourceEl.checked=false", script, StringComparison.Ordinal);
        Assert.Contains("if(scopeEl&&scopeEl.checked&&questsSourceEl&&!questsSourceEl.checked){ scopeEl.checked=false", script, StringComparison.Ordinal);
        Assert.DoesNotContain("qbItemsSummaryRemaining", script, StringComparison.Ordinal);
        Assert.DoesNotContain("qbItemsSearch", script, StringComparison.Ordinal);
        Assert.Contains("foundInRaid", script, StringComparison.Ordinal);
        Assert.Contains("lastItemInventoryStacks", script, StringComparison.Ordinal);
        Assert.Contains("data-qb-item-objective-id", script, StringComparison.Ordinal);
        Assert.Contains("QbItemsAllocation.allocate", script, StringComparison.Ordinal);
        Assert.Contains("row.tabIndex=active?0:-1", script, StringComparison.Ordinal);
        Assert.Contains("event.key==='ArrowDown'", script, StringComparison.Ordinal);
        Assert.Contains("event.key==='Home'", script, StringComparison.Ordinal);
        Assert.DoesNotContain("lastItemInventoryByTpl", script, StringComparison.Ordinal);
        Assert.DoesNotContain("qualified found-in-raid owned", script, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsRendererUsesClearCompactQuantityLabels()
    {
        var html = new StringBuilder();

        QuestBoardItemsViewRenderer.Render(
            html,
            [RowFor("ordinary-quest", "Debut", "ordinary-item", "MP-133 shotgun", foundInRaid: false)]);
        var rendered = html.ToString();

        Assert.Contains("<span>Total Remaining <strong data-qb-item-remaining>", rendered, StringComparison.Ordinal);
        Assert.Contains("<span>Total in stash <strong data-qb-item-owned>", rendered, StringComparison.Ordinal);
        Assert.Contains("<span>Needed soon <strong data-qb-item-metric=\"soon\">", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-item-required>", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("data-qb-item-allocated>", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemsListUsesPageScrollingWhileTheDetailPaneStaysSticky()
    {
        var css = QuestBoardItemsPaneCss.Value;
        var responsiveCss = QuestBoardResponsiveCss.Value;

        Assert.Contains(".qbItemsGroups { display: flex; flex-direction: column; overflow: visible", css, StringComparison.Ordinal);
        Assert.Contains(".qbItemsInfo { position: sticky", css, StringComparison.Ordinal);
        Assert.Contains("height: calc(100dvh - var(--qb-pane-sticky-top)", css, StringComparison.Ordinal);
        Assert.Contains(".qbItemsInfo { position: static; top: auto; align-self: stretch; height: auto; }", responsiveCss, StringComparison.Ordinal);
    }

    [Fact]
    public void ItemAllocationHandlesProgressQualifiersAndSharedStockConservatively()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"nyx-items-allocation-{Guid.NewGuid():N}.js");
        var assertions = """
const policy=globalThis.QbItemsAllocation;
function assert(value,message){if(!value)throw new Error(message);}

assert(policy.outstanding(10,2,1,4,true,'HandoverItem')===6,'partial hand-in progress must reduce outstanding stock');
assert(policy.outstanding(10,4,1,0,false,'HandoverItem')===0,'completed quests must have no outstanding stock');
assert(policy.outstanding(10,2,0,0,false,'HandoverItem')===0,'completed objectives must have no outstanding stock');
assert(policy.outstanding(10,2,1,4,true,'FindItem')===10,'find progress must not be subtracted from current inventory again');
assert(policy.progressCredit(10,2,1,4,true,'FindItem')===4,'standalone find progress must be retained as overlapping credit');

const shared=policy.allocate([
  {key:'standard',order:0,required:6,foundInRaid:false,templateIds:['shared']},
  {key:'fir',order:1,required:5,foundInRaid:true,templateIds:['shared']}
],[
  {templateId:'shared',count:5,foundInRaid:true},
  {templateId:'shared',count:4,foundInRaid:false}
]);
assert(shared.fir.allocated===5&&shared.fir.remaining===0,'FiR stock must be reserved for FiR requirements first');
assert(shared.standard.allocated===4&&shared.standard.remaining===2,'standard requirements must not reuse allocated FiR stock');

const find=policy.allocate([
  {key:'find',required:10,handInRequired:0,progressCredit:8,foundInRaid:false,templateIds:['find-item']}
],[{templateId:'find-item',count:6,foundInRaid:false}]);
assert(find.find.allocated===6&&find.find.remaining===2,'standalone find readiness must use max(progress, stock), not their sum');

const qualified=policy.allocate([
  {key:'qualified',required:10,foundInRaid:false,templateIds:['q'],dogtagLevel:25,minDurability:50,maxDurability:75,isEncoded:true}
],[
  {templateId:'q',count:1,foundInRaid:false,dogtagLevel:24,durabilityPercent:50,isEncoded:true},
  {templateId:'q',count:2,foundInRaid:false,dogtagLevel:25,durabilityPercent:49,isEncoded:true},
  {templateId:'q',count:3,foundInRaid:false,dogtagLevel:25,durabilityPercent:50,isEncoded:false},
  {templateId:'q',count:4,foundInRaid:false,dogtagLevel:25,durabilityPercent:50,isEncoded:true},
  {templateId:'q',count:5,foundInRaid:false,dogtagLevel:25,durabilityPercent:76,isEncoded:true},
  {templateId:'q',count:6,foundInRaid:false,dogtagLevel:25,durabilityPercent:null,isEncoded:true}
]);
assert(qualified.qualified.owned===4&&qualified.qualified.allocated===4&&qualified.qualified.remaining===6,'only qualifier-matching stock may be counted or allocated');
assert(policy.matchesQualifiers({templateIds:['q'],isEncoded:false},{templateId:'q',isEncoded:true})===true,'ordinary isEncoded=false conditions intentionally do not constrain stock');

const overlap=policy.allocate([
  {key:'any',order:0,required:5,foundInRaid:false,templateIds:['a','b']},
  {key:'exact',order:1,required:5,foundInRaid:false,templateIds:['a']}
],[{templateId:'a',count:5,foundInRaid:false}]);
assert(overlap.exact.allocated===5,'the more constrained exact requirement must allocate first');
assert(overlap.any.allocated===0&&overlap.any.remaining===5,'overlapping any-of stock must not be reused');
""";

        try
        {
            File.WriteAllText(tempPath, QuestBoardItemsAllocationScript.Value + Environment.NewLine + assertions);
            var startInfo = new ProcessStartInfo("node")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            };
            startInfo.ArgumentList.Add(tempPath);
            using var process = Process.Start(startInfo);
            Assert.NotNull(process);
            var standardError = process!.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, standardError);
        }
        finally
        {
            File.Delete(tempPath);
        }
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

    private static Row RowFor(
        string questId,
        string questTitle,
        string templateId,
        string itemLabel,
        bool foundInRaid,
        int quantity = 1,
        int? dogtagLevel = null,
        double? minDurability = null,
        double? maxDurability = null,
        bool? isEncoded = null)
    {
        var objective = Objective(
            $"objective-{questId}",
            [new QuestItemRequirementDto(
                [templateId],
                [itemLabel],
                quantity,
                foundInRaid,
                "Exact",
                DogtagLevel: dogtagLevel,
                MinDurability: minDurability,
                MaxDurability: maxDurability,
                IsEncoded: isEncoded)]);
        var quest = new QuestBranchDto(
            QuestId: questId,
            QuestName: questTitle,
            Title: questTitle,
            TraderId: "trader",
            MinLevel: 1,
            RequiredSide: "Pmc",
            PrerequisiteQuestIds: [],
            StartRequirements: [],
            Rewards: [],
            StartingItems: [],
            FailRewards: [],
            CompletionState: "Success",
            AcceptDelaySecondsMin: null,
            AcceptDelaySecondsMax: null,
            LeadsTo: [],
            UnlockedBy: [],
            LinkedOtherTraderQuests: [],
            Objectives: [objective],
            FailConditions: [],
            FailRules: []);
        var trader = new QuestTreeTraderDto("trader", "Trader", [quest]);
        return new Row(
            trader,
            quest,
            objective,
            Order: 0,
            Depth: 0,
            ObjectiveNumber: "1",
            IsOptional: false,
            IsGated: false,
            IsGating: false,
            UnlocksCount: 0,
            GatedByConditionIds: [],
            UnlocksConditionIds: []);
    }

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
