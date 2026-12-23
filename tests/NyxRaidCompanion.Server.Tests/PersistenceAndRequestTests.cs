using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;

namespace NyxRaidCompanion.Server.Tests;

public sealed class PersistenceAndRequestTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PinsAndNotesRetryAfterFiveSecondsOrImmediatelyOnWrite(bool writeDuringBackoff)
    {
        var directory = Directory.CreateTempSubdirectory("nrc-retry-");
        try
        {
            long ticks = 0;
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var pinsPath = Path.Combine(directory.FullName, "pins.json");
            var notesPath = Path.Combine(directory.FullName, "notes.json");
            File.WriteAllText(pinsPath, "{");
            File.WriteAllText(notesPath, "{");
            var pins = new PinnedTasksStore(logger, pinsPath, () => ticks);
            var notes = new TaskNotesStore(notesPath, logger, () => ticks);
            Assert.StartsWith("unavailable:", pins.GetProfileRevision("a"));
            Assert.StartsWith("unavailable:", notes.GetProfileRevision("a"));

            File.WriteAllText(pinsPath, "{}");
            File.WriteAllText(notesPath, "{}");
            new PinnedTasksStore(logger, pinsPath).SetPinnedTaskIds("a", ["q1"]);
            new TaskNotesStore(notesPath).SetNote("a", "q1", "saved");
            ticks = 4_999;
            Assert.StartsWith("unavailable:", pins.GetProfileRevision("a"));
            Assert.StartsWith("unavailable:", notes.GetProfileRevision("a"));

            if (writeDuringBackoff)
            {
                pins.SetPinnedTaskIds("b", ["q2"]);
                notes.SetNote("b", "q2", "new");
                Assert.Equal(["q2"], pins.GetPinnedTaskIds("b"));
                Assert.Equal("new", notes.GetNotes("b")["q2"]);
            }
            else
            {
                ticks = 5_000;
            }

            Assert.Equal(["q1"], pins.GetPinnedTaskIds("a"));
            Assert.Equal("saved", notes.GetNotes("a")["q1"]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void LegacyPinsSurviveLoadingAndSavingTheCanonicalDocument()
    {
        var directory = Directory.CreateTempSubdirectory("nrc-pins-migration-");
        try
        {
            var path = Path.Combine(directory.FullName, "pins.json");
            File.WriteAllText(path, """
                {
                  "byProfileId": {"profile-a":["current"]},
                  "pinnedQuestIds": {"profile-a":["legacy"],"profile-b":["other"]},
                  "hideoutByProfileId": {"profile-a":["10:2"]},
                  "craftsByProfileId": {"profile-a":["craft"]}
                }
                """);
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var store = new PinnedTasksStore(logger, path);

            Assert.Equal(["current", "legacy"], store.GetPinnedTaskIds("profile-a"));
            Assert.Equal(["other"], store.GetPinnedTaskIds("profile-b"));
            store.SetPinnedTaskIds("profile-c", ["new"]);

            var reloaded = new PinnedTasksStore(logger, path);
            Assert.Equal(["current", "legacy"], reloaded.GetPinnedTaskIds("profile-a"));
            Assert.Equal(["other"], reloaded.GetPinnedTaskIds("profile-b"));
            Assert.Equal(["new"], reloaded.GetPinnedTaskIds("profile-c"));
            Assert.Equal(["10:2"], reloaded.GetPinnedHideoutTargets("profile-a"));
            Assert.Equal(["craft"], reloaded.GetPinnedCraftIds("profile-a"));
            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.False(saved.RootElement.TryGetProperty("pinnedQuestIds", out _));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void TaskNotesPreserveLegacyProfileNotesAndLiteralNoteIds()
    {
        var directory = Directory.CreateTempSubdirectory("nrc-notes-migration-");
        try
        {
            var path = Path.Combine(directory.FullName, "notes.json");
            File.WriteAllText(path, """
                {
                  "profiles":{"profile-a":{"quest-original":"Existing note"}},
                  "questNotes":{"profile-a":{"quest-legacy":"Legacy note"}}
                }
                """);
            var store = new TaskNotesStore(path);
            store.SetNote("profile-a", "task-new", "New note");

            var notes = new TaskNotesStore(path).GetNotes("profile-a");
            Assert.Equal("Existing note", notes["quest-original"]);
            Assert.Equal("Legacy note", notes["quest-legacy"]);
            Assert.Equal("New note", notes["task-new"]);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void AtomicWriterReplacesFileWithoutLeavingTemporaryFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"nyx-atomic-writer-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "settings.json");

        try
        {
            AtomicFileWriter.WriteAllText(path, "first");
            AtomicFileWriter.WriteAllText(path, "second");

            Assert.Equal("second", File.ReadAllText(path));
            Assert.Empty(Directory.EnumerateFiles(directory, "*.tmp"));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task JsonBodyReaderParsesValidBodyAndRewindsStream()
    {
        var json = Encoding.UTF8.GetBytes("{\"enabled\":true}");
        var context = CreateJsonPostContext(json, json.Length);

        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.Success, result.Status);
        Assert.True(result.Document!.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task JsonBodyReaderAcceptsBodyWithoutContentLength()
    {
        var json = Encoding.UTF8.GetBytes("{\"enabled\":true}");
        var context = CreateJsonPostContext(json, contentLength: null);

        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.Success, result.Status);
        Assert.True(result.Document!.RootElement.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task JsonBodyReaderRejectsOversizedBodyWithSpecificError()
    {
        var context = CreateJsonPostContext(
            "{}"u8.ToArray(),
            RaidBoardEndpointUtilities.MaxJsonRequestBodyBytes + 1L);
        context.Response.Body = new MemoryStream();

        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
        var rejected = await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, result);

        Assert.Equal(JsonBodyReadStatus.TooLarge, result.Status);
        Assert.True(rejected);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
    }

    [Fact]
    public async Task JsonBodyReaderEnforcesStreamingLimitWithoutContentLength()
    {
        var body = new byte[RaidBoardEndpointUtilities.MaxJsonRequestBodyBytes + 1];
        var context = CreateJsonPostContext(body, contentLength: null);

        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.TooLarge, result.Status);
        Assert.Null(result.Document);
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task JsonBodyReaderDistinguishesUnsupportedMediaType()
    {
        var context = CreateJsonPostContext("{}"u8.ToArray(), 2);
        context.Request.ContentType = "text/plain";
        context.Response.Body = new MemoryStream();

        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
        var rejected = await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, result);

        Assert.Equal(JsonBodyReadStatus.UnsupportedMediaType, result.Status);
        Assert.True(rejected);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, context.Response.StatusCode);
    }

    [Fact]
    public void JsonFileStoreReportsCorruptDataAndReturnsDefault()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"nyx-json-store-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "settings.json");
        Directory.CreateDirectory(directory);
        File.WriteAllText(path, "{not-json");
        string? reportedFailure = null;
        var fallback = new TestSettings("fallback");

        try
        {
            var loaded = JsonFileBackedStore.LoadOrDefault(
                path,
                fallback,
                reportFailure: message => reportedFailure = message);

            Assert.Same(fallback, loaded);
            Assert.Contains(path, reportedFailure, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed record TestSettings(string Value);
}
