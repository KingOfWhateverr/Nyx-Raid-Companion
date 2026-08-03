using System.Text;
using Microsoft.AspNetCore.Http;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Web.Endpoints;
using NyxsQuestTracker.Server.Web.Requests;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class PersistenceAndRequestTests
{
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
        var context = CreateJsonPost(json, json.Length);

        using var result = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.Success, result.Status);
        Assert.True(result.Document!.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task JsonBodyReaderAcceptsBodyWithoutContentLength()
    {
        var json = Encoding.UTF8.GetBytes("{\"enabled\":true}");
        var context = CreateJsonPost(json, contentLength: null);

        using var result = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.Success, result.Status);
        Assert.True(result.Document!.RootElement.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task JsonBodyReaderRejectsOversizedBodyWithSpecificError()
    {
        var context = CreateJsonPost(
            "{}"u8.ToArray(),
            QuestBoardEndpointUtilities.MaxJsonRequestBodyBytes + 1L);
        context.Response.Body = new MemoryStream();

        using var result = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
        var rejected = await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, result);

        Assert.Equal(JsonBodyReadStatus.TooLarge, result.Status);
        Assert.True(rejected);
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, context.Response.StatusCode);
    }

    [Fact]
    public async Task JsonBodyReaderEnforcesStreamingLimitWithoutContentLength()
    {
        var body = new byte[QuestBoardEndpointUtilities.MaxJsonRequestBodyBytes + 1];
        var context = CreateJsonPost(body, contentLength: null);

        using var result = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);

        Assert.Equal(JsonBodyReadStatus.TooLarge, result.Status);
        Assert.Null(result.Document);
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task JsonBodyReaderDistinguishesUnsupportedMediaType()
    {
        var context = CreateJsonPost("{}"u8.ToArray(), 2);
        context.Request.ContentType = "text/plain";
        context.Response.Body = new MemoryStream();

        using var result = await QuestBoardEndpointUtilities.ReadJsonBodyAsync(context);
        var rejected = await QuestBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, result);

        Assert.Equal(JsonBodyReadStatus.UnsupportedMediaType, result.Status);
        Assert.True(rejected);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, context.Response.StatusCode);
    }

    [Fact]
    public async Task GetRequestsCannotTriggerMutatingOptions()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Get;
        context.Response.Body = new MemoryStream();

        var rejected = await QuestBoardEndpointUtilities.RejectGetMutationAsync(
            context,
            mutationRequested: true);

        Assert.True(rejected);
        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
    }

    [Fact]
    public void QuestBoardRequestParsesQueryOnceWithStableDefaultsAndAliases()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString(
            "?trader=%20Prapor%20&hideCompleted=off&objectives=yes&dense=invalid");

        var request = QuestBoardRequest.FromQuery(context.Request.Query);

        Assert.Equal("Prapor", request.Trader);
        Assert.False(request.HideCompleted);
        Assert.True(request.HideLocked);
        Assert.True(request.ShowObjectiveDetails);
        Assert.False(request.DenseMode);
    }

    [Fact]
    public void QuestBoardRequestTreatsBareDisplayFlagsAsEnabled()
    {
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?dense&objectives&graphCompact");

        var request = QuestBoardRequest.FromQuery(context.Request.Query);

        Assert.True(request.DenseMode);
        Assert.True(request.ShowObjectiveDetails);
        Assert.True(request.GraphCompactMode);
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

    private static DefaultHttpContext CreateJsonPost(byte[] body, long? contentLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = contentLength;
        context.Request.Body = new MemoryStream(body);
        return context;
    }

    private sealed record TestSettings(string Value);
}
