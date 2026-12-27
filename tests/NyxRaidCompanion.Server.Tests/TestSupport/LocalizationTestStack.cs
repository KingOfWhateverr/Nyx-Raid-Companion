using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;
using SPTarkov.Server.Core.Utils.Json;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class LocalizationTestStack
{
    internal static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames) CreateLocalizationStack(
        IReadOnlyDictionary<string, string> englishEntries, TemplateTable? templates = null, TradersTable? traders = null)
        => CreateLocalizationStack(traders ?? new TradersTable(),
            new() { ["en"] = new(englishEntries) }, templates: templates);

    internal static (SptLocaleCatalog Catalog, SptDisplayNameResolver DisplayNames) CreateLocalizationStack(
        TradersTable traders,
        Dictionary<string, Dictionary<string, string>>? localesByCode = null,
        LocaleSettingsStore? localeSettings = null,
        TemplateTable? templates = null)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var localeServiceLogger = TestLoggerFactory.Create<LocaleService>();

        var global = new Dictionary<string, LazyLoad<GlobalLocaleDictionary>>(StringComparer.OrdinalIgnoreCase);
        if (localesByCode is not null)
        {
            foreach (var (code, entries) in localesByCode)
            {
                var dict = new GlobalLocaleDictionary();
                foreach (var (k, v) in entries)
                {
                    dict[k] = v;
                }

                global[code] = new LazyLoad<GlobalLocaleDictionary>(() => dict, cacheValue: true);
            }
        }

        var localeTable = new LocaleTable
        {
            Global = global,
            Menu = [],
            Languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["en"] = "English" },
        };
        var localeCatalog = new SptLocaleCatalog(
            logger,
            new LocaleService(
                localeServiceLogger,
                localeTable,
                new LocaleConfig
                {
                    GameLocale = "en",
                    ServerLocale = "en",
                    ServerSupportedLocales = ["en"],
                    Fallbacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                }),
            localeSettings);
        return (localeCatalog, CreateDisplayNames(localeCatalog, new SptItemTemplateCatalog(templates ?? CreateEmptyTemplateTable()), traders));
    }

    internal static SptDisplayNameResolver CreateDisplayNames(SptLocaleCatalog localeCatalog, SptItemTemplateCatalog templates, TradersTable traders)
    {
        var fallback = new GlobalLocaleFallbackScanner(localeCatalog);
        var taskLocale = new TaskLocaleTextResolver(localeCatalog);
        return new SptDisplayNameResolver(
            localeCatalog,
            taskLocale,
            new ItemDisplayNameResolver(localeCatalog, templates),
            new TraderDisplayNameResolver(new SptTraderCatalog(traders)),
            new CustomizationDisplayNameResolver(localeCatalog, fallback),
            new AchievementDisplayNameResolver(localeCatalog, fallback));
    }
}
