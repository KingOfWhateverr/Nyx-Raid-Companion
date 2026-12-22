using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class JsonFileBackedStoreTests
{
    [Theory]
    [InlineData("{")]
    [InlineData("[1,2,3]")]
    public void CorruptDocumentsAreBackedUpWithoutReplacingEarlierRecoveryFiles(string content)
    {
        using var temp = new TempTestDirectory();
        var path = temp.FilePath("settings.json");
        File.WriteAllText(path, content);
        var result = JsonFileBackedStore.Read(path, 1, _ => "valid", null);
        Assert.Equal(JsonStoreLoadStatus.CorruptJson, result.Status);
        // Reserve the current second and nearby timestamps across a clock tick.
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 10; i++) File.WriteAllText($"{path}.corrupt.{now.AddSeconds(i):yyyyMMddHHmmss}.bak", "prior");
        JsonFileBackedStore.PrepareWrite(path, result);
        var backups = Directory.GetFiles(temp.FullName, "settings.json.corrupt.*.bak");
        Assert.Equal(11, backups.Length);
        var backup = Assert.Single(backups, p => File.ReadAllText(p) == content);
        Assert.EndsWith($"{now.AddSeconds(10):yyyyMMddHHmmss}.bak", backup, StringComparison.Ordinal);
    }

    [Fact]
    public void NewerSchemaRefusesWrite()
    {
        using var temp = new TempTestDirectory();
        var path = temp.FilePath("settings.json");
        const string json = """{"schemaVersion":2,"future":true}""";
        File.WriteAllText(path, json);
        var result = JsonFileBackedStore.Read(path, 1, _ => "parsed", null);
        Assert.Equal(JsonStoreLoadStatus.UnsupportedSchema, result.Status);
        Assert.Throws<IOException>(() => JsonFileBackedStore.PrepareWrite(path, result));
        Assert.Equal(json, File.ReadAllText(path));
    }
}
