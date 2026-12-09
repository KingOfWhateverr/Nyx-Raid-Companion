using System.Text.RegularExpressions;
using SPTarkov.Server.Web;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class MetadataTests
{
    [Fact]
    public void RuntimeMetadataUsesGeneratedBuildVersions()
    {
        var metadata = new global::NyxsQuestTracker.NyxsQuestTrackerMetadata();
        var expectedRange = new SemanticVersioning.Range(global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.SptVersionRange);

        Assert.Equal(global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.ModVersion, metadata.Version.ToString());
        Assert.Equal(expectedRange.ToString(), metadata.SptVersion.ToString());
        Assert.True(metadata.SptVersion.IsSatisfied(new SemanticVersioning.Version(global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.SptVersion)));
        Assert.Equal("MIT", metadata.License);
        Assert.Matches(new Regex("^[A-Za-z0-9]+$"), metadata.Name);
        Assert.Matches(new Regex("^[A-Za-z0-9]+$"), metadata.Author);
        Assert.Matches(new Regex(@"^com\.[A-Za-z0-9]+\.[A-Za-z0-9]+$"), metadata.ModGuid);
        Assert.False(metadata.HasPrepatcher);
        Assert.IsAssignableFrom<IModBlazorMetadata>(metadata);
        Assert.Equal("/questboard", metadata.HomePage);
    }
}
