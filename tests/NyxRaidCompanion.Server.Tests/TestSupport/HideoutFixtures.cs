using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class HideoutFixtures
{
    private const string SalewaTpl = "544fb45d4bdc2dee738b4568";
    private const string AmmoTpl = "54527ac44bdc2d36668b4567";
    private const string LedxTpl = "5c0530ee86f774697952d952";
    private const string WeaponAk74Tpl = "5644bd2b4bdc2d3b4c8b4572";

    internal static ProfileHideoutProgressSnapshotProvider CreateHideoutProvider(
        TempTestDirectory temp,
        HideoutTable hideout,
        PmcData pmc,
        string profileId,
        string edition,
        JsonUtil jsonUtil,
        TemplateTable? templateTable = null,
        RaidBoardSnapshotCache? snapshotCache = null,
        TradersTable? tradersTable = null)
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var sptProfile = new SptProfile
        {
            ProfileInfo = new SptProfileInfo
            {
                ProfileId = new MongoId(profileId),
                Edition = edition,
            },
            CharacterData = new Characters { PmcData = pmc },
        };
        var profileResolver = CreateProfileResolver(out var saveServer, logger, temp.FilePath($"{Guid.NewGuid():N}.json"), sptProfile);

        var effectiveTemplates = templateTable ?? CreateEmptyTemplateTable();
        var (localeCatalog, display) = CreateLocalizationStack(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["hideout_area_2_name"] = "Lavatory",
                ["hideout_area_10_name"] = "Workbench",
                [$"{AmmoTpl} Name"] = "5.45x39mm BP gs",
                [$"{SalewaTpl} Name"] = "Salewa first aid kit",
                [$"{LedxTpl} Name"] = "LEDX Skin Transilluminator",
                [$"{WeaponAk74Tpl} Name"] = "Kalashnikov AK-74N",
            },
            effectiveTemplates);
        var itemCatalog = new SptItemTemplateCatalog(effectiveTemplates);

        return new ProfileHideoutProgressSnapshotProvider(
            profileResolver,
            new HideoutCatalogFileService(hideout, jsonUtil),
            new HideoutLocaleResolver(localeCatalog),
            display,
            new FirInventoryCounter(),
            new SkillDisplayNameResolver(display),
            snapshotCache ?? new RaidBoardSnapshotCache(),
            new HideoutProductionCatalogFileService(hideout, jsonUtil),
            taskIndexProvider: null,
            saveServer: saveServer,
            itemTemplateCatalog: itemCatalog,
            tradersTable: tradersTable);
    }

    internal static HideoutProduction CreateRecipe(
        string id,
        HideoutAreas areaType,
        string endProductTpl,
        int count = 1,
        double productionTime = 0d,
        bool locked = false,
        bool needFuelForAllProductionTime = false,
        List<Requirement>? requirements = null)
        => new()
        {
            Id = new MongoId(id),
            AreaType = areaType,
            Requirements = requirements ?? [],
            EndProduct = new MongoId(endProductTpl),
            Count = count,
            ProductionTime = productionTime,
            Continuous = false,
            Locked = locked,
            IsCodeProduction = false,
            IsEncoded = false,
            NeedFuelForAllProductionTime = needFuelForAllProductionTime,
            ProductionLimitCount = 0,
        };
}
