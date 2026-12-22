using System.Reflection;
using System.Text;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RequestAndPersistenceSecurityTests
{
    [Fact]
    public void RefusingOverwritePreservesFileAndRemovesTemporaryCopy()
    {
        using var temp = new TempTestDirectory();
        var path = temp.FilePath("settings.json");
        File.WriteAllText(path, "original");
        Assert.Throws<IOException>(() => AtomicFileWriter.WriteAllText(path, "replacement", overwrite: false));
        Assert.Equal("original", File.ReadAllText(path));
        Assert.Equal(path, Assert.Single(Directory.GetFiles(temp.FullName)));
    }

    [Theory]
    [InlineData("", 400, "missing_body")]
    [InlineData("{", 400, "invalid_json")]
    [InlineData(null, 413, "request_body_too_large")]
    public async Task InvalidBodiesReturnSpecificErrors(string? body, int status, string error)
    {
        var bytes = body is null ? new byte[4 * 1024 * 1024 + 1] : Encoding.UTF8.GetBytes(body);
        var context = CreateJsonPostContext(bytes, body is null ? 16 : bytes.Length);
        context.Response.Body = new MemoryStream();
        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
        Assert.True(await RaidBoardEndpointUtilities.WriteJsonBodyErrorIfAnyAsync(context, result, bodyRequired: true));
        Assert.Equal(status, context.Response.StatusCode);
        using var document = ReadResponseJson(context);
        Assert.Equal(error, document.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task StructuredJsonMediaTypeIsAccepted()
    {
        var context = CreateJsonPostContext("{}"u8.ToArray(), 2);
        context.Request.ContentType = "application/problem+json";
        using var result = await RaidBoardEndpointUtilities.ReadJsonBodyAsync(context);
        Assert.Equal(JsonBodyReadStatus.Success, result.Status);
    }

    public class LogProbe : DispatchProxy
    {
        public int Errors { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "Error") Errors++;
            return null;
        }
    }

    [Fact]
    public void RepeatedFailuresAreSuppressedPerOperation()
    {
        var logger = DispatchProxy.Create<ISptLogger<NyxRaidCompanionMod>, LogProbe>();
        var key = Guid.NewGuid().ToString("N");
        void Log(string operation) => RaidBoardEndpointUtilities.LogFailureRateLimited(logger, operation, new IOException());
        Log(key);
        Log(key);
        Assert.Equal(1, ((LogProbe)logger).Errors);
        Log(key + "-other");
        Assert.Equal(2, ((LogProbe)logger).Errors);
    }
}
