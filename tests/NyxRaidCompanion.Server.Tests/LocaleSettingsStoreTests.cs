using System.Text.Json;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class LocaleSettingsStoreTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";

    [Fact]
    public void CorruptSettingsBackOffAndUnsupportedSelectionStillResolves()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var path = IOPath.Combine(dir.FullName, "profile-selection.json");
            var localePath = IOPath.Combine(dir.FullName, "locale.json");
            File.WriteAllText(path, "{");
            File.WriteAllText(localePath, "{");
            var selection = new SelectedProfileStore(logger, path);
            var locale = new LocaleSettingsStore(logger, null, () => "en", localePath);
            Assert.Null(selection.TryGetSelectedProfileId());
            Assert.Equal("en", locale.Get().LocaleCode);

            File.WriteAllText(path, JsonSerializer.Serialize(new { ProfileId = ProfileBId }));
            File.WriteAllText(localePath, """{"LocaleCode":"ru"}""");
            Assert.Null(selection.TryGetSelectedProfileId());
            Assert.Equal("en", locale.Get().LocaleCode);
            Assert.Equal(ProfileBId, new SelectedProfileStore(logger, path).TryGetSelectedProfileId());
            Assert.Equal("ru", new LocaleSettingsStore(logger, null, () => "en", localePath).Get().LocaleCode);

            const string future = """{"schemaVersion":99}""";
            File.WriteAllText(path, future);
            var resolver = CreateProfileResolver(logger, path, CreateSptProfile(ProfileAId, "Alpha", "Usec", 1, "standard"));
            Assert.Equal(ProfileAId, resolver.Resolve(null).ProfileId);
            Assert.Equal(ProfileAId, resolver.Resolve(null).ProfileId);
            Assert.Equal(future, File.ReadAllText(path));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void LocaleSettingsStoreDoesNotLatchWhileDiscoveryEmptyOrLockedAndHonorsSchemaBounds()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-locale-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            var localePath = IOPath.Combine(tempDir.FullName, "locale.json");
            File.WriteAllText(localePath, """{"LocaleCode":"ru","schemaVersion":1}""");

            var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var localeTable = new LocaleTable
            {
                Global = [],
                Menu = [],
                Languages = languages,
            };
            var discovery = new SptGlobalLocaleDiscovery(localeTable);
            var store = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: () => "ru", localePath);

            // 1) Before LocaleTable.Languages is populated, Get() falls back to "en" WITHOUT latching _loaded.
            Assert.Equal("en", store.Get().LocaleCode);

            // Once SPT populates Languages, the same store instance re-reads locale.json and resolves "ru".
            languages["en"] = "English";
            languages["ru"] = "Русский";
            Assert.Equal("ru", store.Get().LocaleCode);

            // 2) Transient lock does not latch "en" on a fresh store instance, and Save throws IOException while locked.
            long ticks = 0;
            var lockedStore = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: null, localePath, () => ticks);
            using (var lockStream = new FileStream(localePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal("en", lockedStore.Get().LocaleCode);
                Assert.Throws<IOException>(() => lockedStore.Save(new LocaleSettingsStore.LocaleSettingsDto("en")));
            }

            Assert.Equal("en", lockedStore.Get().LocaleCode);
            ticks += 4999;
            Assert.Equal("en", lockedStore.Get().LocaleCode);
            ticks++;
            Assert.Equal("ru", lockedStore.Get().LocaleCode);

            // 3) Future schemaVersion > 1 refuses to overwrite on Save.
            var futurePath = IOPath.Combine(tempDir.FullName, "future-locale.json");
            File.WriteAllText(futurePath, """{"LocaleCode":"ru","schemaVersion":99}""");
            var futureStore = new LocaleSettingsStore(logger, discovery, desiredLocaleProvider: null, futurePath);
            Assert.Equal("en", futureStore.Get().LocaleCode);
            Assert.Throws<IOException>(() => futureStore.Save(new LocaleSettingsStore.LocaleSettingsDto("ru")));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
