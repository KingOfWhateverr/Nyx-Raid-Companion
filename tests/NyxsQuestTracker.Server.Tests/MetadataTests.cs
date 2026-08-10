using SPTarkov.Server.Web;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class MetadataTests
{
    [Fact]
    public void RuntimeMetadataUsesGeneratedBuildVersions()
    {
        var metadata = new global::NyxsQuestTracker.NyxsQuestTrackerMetadata();

        Assert.Equal(global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.ModVersion, metadata.Version.ToString());
        Assert.Equal(global::NyxsQuestTracker.NyxsQuestTrackerBuildInfo.SptVersion, metadata.SptVersion.ToString());
        Assert.False(metadata.HasPrepatcher);
        Assert.IsAssignableFrom<IModBlazorMetadata>(metadata);
        Assert.Equal("/questboard", metadata.HomePage);
    }
}
