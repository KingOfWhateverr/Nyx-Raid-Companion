using NyxsQuestTracker.Server.Localization;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class SptLocaleCatalogTests
{
    private static readonly string[] s_expectedLocaleCodes = ["en", "fr", "ge"];

    [Fact]
    public void SnapshotCopyPreservesEnglishEntriesWithCaseInsensitiveLookup()
    {
        var english = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["quest.name"] = "English quest",
            ["quest.description"] = "English description"
        };

        var snapshot = SptLocaleCatalog.CopyLocaleDictionary(english);

        Assert.Equal("English quest", snapshot["QUEST.NAME"]);
        Assert.Equal("English description", snapshot["quest.description"]);
    }

    [Fact]
    public void DiscoveryUsesInjectedEftLanguageCodes()
    {
        var locales = new LocaleTable
        {
            Global = [],
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["fr"] = "French",
                ["en"] = "English",
                ["ge"] = "German"
            }
        };
        var discovery = new SptGlobalLocaleDiscovery(locales);

        Assert.Equal(s_expectedLocaleCodes, discovery.DiscoverGlobalLocaleCodes());
    }
}
