using System.Text;
using Microsoft.AspNetCore.Http;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Web.Endpoints;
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

        using var document = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);

        Assert.NotNull(document);
        Assert.True(document!.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(0, context.Request.Body.Position);
    }

    [Fact]
    public async Task JsonBodyReaderRejectsOversizedBody()
    {
        var context = CreateJsonPost(
            "{}"u8.ToArray(),
            QuestBoardEndpointUtilities.MaxJsonRequestBodyBytes + 1L);

        using var document = await QuestBoardEndpointUtilities.TryParseJsonBodyAsync(context);

        Assert.Null(document);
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

    private static DefaultHttpContext CreateJsonPost(byte[] body, long contentLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = contentLength;
        context.Request.Body = new MemoryStream(body);
        return context;
    }
}
