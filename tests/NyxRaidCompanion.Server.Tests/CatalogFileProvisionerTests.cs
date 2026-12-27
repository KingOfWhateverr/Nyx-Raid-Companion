using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class CatalogFileProvisionerTests
{
    [Theory]
    [InlineData(true, false, CatalogFileProvisioner.Result.CopiedFromMaster, "master")]
    [InlineData(false, false, CatalogFileProvisioner.Result.CreatedEmpty, "empty")]
    [InlineData(true, true, CatalogFileProvisioner.Result.Existing, "existing")]
    public void ProvisioningPreservesRuntimeAndFallsBackOnGenerationFailure(bool master, bool existing, CatalogFileProvisioner.Result expected, string content)
    {
        using var temp = new TempTestDirectory();
        var path = temp.FilePath("runtime.json");
        var source = temp.FilePath("master.json");
        if (master) File.WriteAllText(source, "master");
        if (existing) File.WriteAllText(path, "existing");
        int attempts = 0;
        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(path, source, temp.FullName, _ => { attempts++; throw new IOException(); }, p => File.WriteAllText(p, "empty"));
        Assert.Equal(expected, result);
        Assert.Equal(content, File.ReadAllText(path));
        Assert.Equal(master ? 0 : 1, attempts);
    }
}
