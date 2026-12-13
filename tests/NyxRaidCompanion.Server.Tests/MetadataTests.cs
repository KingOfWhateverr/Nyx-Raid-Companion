using SPTarkov.Server.Web;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class MetadataTests
{
    [Fact]
    public void RuntimeMetadataUsesGeneratedBuildVersions()
    {
        var metadata = new global::NyxRaidCompanion.NyxRaidCompanionMetadata();
        var expectedRange = new SemanticVersioning.Range(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.SptVersionRange);

        Assert.Equal(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.ModVersion, metadata.Version.ToString());
        Assert.Equal(expectedRange.ToString(), metadata.SptVersion.ToString());
        Assert.True(metadata.SptVersion.IsSatisfied(new SemanticVersioning.Version(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.SptVersion)));
        Assert.Equal("MIT", metadata.License);
        Assert.Equal("com.KingofWhateverr.nyxraidcompanion", metadata.ModGuid);
        Assert.Equal("Nyx Raid Companion", metadata.Name);
        Assert.Equal("KingofWhateverr", metadata.Author);
        Assert.Equal("https://github.com/KingOfWhateverr/Nyx-Raid-Companion", metadata.Url);
        Assert.False(metadata.HasPrepatcher);
        Assert.IsAssignableFrom<IModBlazorMetadata>(metadata);
        Assert.Equal("/raidboard", metadata.HomePage);
    }
}
