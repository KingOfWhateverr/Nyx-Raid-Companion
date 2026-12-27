using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Items;
using SPTarkov.Server.Core.Models.Eft.Common;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.MapFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class AccessKeyTests
{
    [Fact]
    public void TaskKeyCatalogOmitsLabsEntryKeycardWhenAccessKeysEmptyWhilePreservingRoomCards()
    {
        // Empty Laboratory.Base.AccessKeys omits Labs access keycard even if AccessKeysPvE still contains it,
        // preserves Labs room keycards, excludes it from GetAllKeyTemplateIds(), and changes GetContentHash().
        const string labsAccessTpl = "5c94bbff86f7747ee735c08f";
        const string labsBlackRoomTpl = "5c1d0f4986f7744bb01837fa";
        const string labsTaskId = "692000000000000000000001";

        var dto = new TaskKeyFileDto
        {
            Tasks = new Dictionary<string, List<TaskKeyFileEntryDto>>(StringComparer.OrdinalIgnoreCase)
            {
                [labsTaskId] =
                [
                    new TaskKeyFileEntryDto { Tpl = labsAccessTpl, MapId = "laboratory", Room = "Labs Entry", Optional = false },
                    new TaskKeyFileEntryDto { Tpl = labsBlackRoomTpl, MapId = "laboratory", Room = "Black Keycard Room", Optional = false },
                ],
            },
        };

        var labsRequiredTable = CreateLocationTable(
            laboratory: new Location
            {
                Base = Activator.CreateInstance<LocationBase>() with
                {
                    Id = "laboratory",
                    AccessKeys = [labsAccessTpl],
                    AccessKeysPvE = [labsAccessTpl],
                },
            });
        var labsFreeTable = CreateLocationTable(
            laboratory: new Location
            {
                Base = Activator.CreateInstance<LocationBase>() with
                {
                    Id = "laboratory",
                    AccessKeys = [],
                    AccessKeysPvE = [labsAccessTpl],
                },
            });

        var requiredCatalog = TaskKeyCatalog.CreateForTests(dto, labsRequiredTable);
        var freeCatalog = TaskKeyCatalog.CreateForTests(dto, labsFreeTable);

        Assert.Equal(2, requiredCatalog.GetEntriesForTask(labsTaskId).Count);
        Assert.Contains(labsAccessTpl, requiredCatalog.GetAllKeyTemplateIds());

        var freeEntries = freeCatalog.GetEntriesForTask(labsTaskId);
        var preserved = Assert.Single(freeEntries);
        Assert.Equal(labsBlackRoomTpl, preserved.Tpl);
        Assert.DoesNotContain(labsAccessTpl, freeCatalog.GetAllKeyTemplateIds());
        Assert.Contains(labsBlackRoomTpl, freeCatalog.GetAllKeyTemplateIds());
        Assert.NotEqual(requiredCatalog.GetContentHash(), freeCatalog.GetContentHash());
    }
}
