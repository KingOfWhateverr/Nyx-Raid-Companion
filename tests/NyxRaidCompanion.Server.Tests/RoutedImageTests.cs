using NyxRaidCompanion.Server.Localization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using IOPath = System.IO.Path;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RoutedImageTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";

    [Fact]
    public void TaskImageResolverAndImageAssetPathResolverServeRoutedModImagesOutsideSptData()
    {
        // Routed .png/.gif quest icons outside SPT_Data/images/quest/icon/ resolve when _imagesDirectory is null,
        // and extensionless route keys resolve to valid on-disk .png files.
        var tempDir = Directory.CreateTempSubdirectory("nrc-routed-img-");
        try
        {
            var pngPath = IOPath.Combine(tempDir.FullName, "custom_quest_icon.png");
            var gifPath = IOPath.Combine(tempDir.FullName, "custom_quest_anim.gif");
            File.WriteAllBytes(pngPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            File.WriteAllBytes(gifPath, [0x47, 0x49, 0x46, 0x38, 0x39, 0x61]);

            const string pngTaskId = "690000000000000000000001";
            const string gifTaskId = "690000000000000000000002";

            var templates = CreateEmptyTemplateTable();
            templates.Quests[new MongoId(pngTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(pngTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Custom PNG Task",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/custom_quest_icon.png",
            };
            templates.Quests[new MongoId(gifTaskId)] = Activator.CreateInstance<SptQuest>() with
            {
                Id = new MongoId(gifTaskId),
                CanShowNotificationsInGame = true,
                Conditions = new QuestConditionTypes { AvailableForFinish = [], AvailableForStart = [], Fail = [] },
                Description = string.Empty,
                Name = "Custom GIF Task",
                TraderId = new MongoId(PraporId),
                Location = "any",
                Type = QuestTypeEnum.Completion,
                Restartable = false,
                Side = "Pmc",
                Image = "/files/quest/icon/custom_quest_anim.gif",
            };

            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/quest/icon/custom_quest_icon", pngPath);
            imageRoutes.AddRoute("/files/quest/icon/custom_quest_anim", gifPath);
            var fileUtil = new FileUtil();

            var resolver = new TaskImageResolver(templates, imageRoutes, fileUtil);
            Assert.True(resolver.TryGetTaskImageFilePath(pngTaskId, out var resolvedPng));
            Assert.Equal(IOPath.GetFullPath(pngPath), resolvedPng);

            Assert.True(resolver.TryGetTaskImageFilePath(gifTaskId, out var resolvedGif));
            Assert.Equal(IOPath.GetFullPath(gifPath), resolvedGif);

            // Extensionless route key resolves to valid on-disk .png via ImageAssetPathResolver.ResolveRoute.
            var resolvedExtensionless = ImageAssetPathResolver.ResolveRoute(
                imageRoutes,
                fileUtil,
                "/files/quest/icon/custom_quest_icon",
                imagesDirectory: null);
            Assert.Equal(IOPath.GetFullPath(pngPath), resolvedExtensionless);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
