using NyxsQuestTracker.Server.Localization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxsQuestTracker.Server.Tests;

public sealed class TraderAvatarResolverTests
{
    private const string TraderId = "abcdefabcdefabcdefabcdef";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-a-mongo-id")]
    [InlineData("gggggggggggggggggggggggg")]
    public void ResolverRejectsMalformedTraderIdsWithoutThrowing(string? traderId)
    {
        var resolver = new TraderAvatarResolver([], new ImageRouterService(), new FileUtil());

        Assert.False(resolver.TryGetAvatarFilePath(traderId, out var filePath));
        Assert.Null(filePath);
        Assert.False(resolver.TryGetAvatarDataUri(traderId, out var dataUri));
        Assert.Null(dataUri);
    }

    [Fact]
    public void ResolverObservesAddedTraderAndRouteAfterPriorMisses()
    {
        var tempDirectory = IOPath.Combine(
            IOPath.GetTempPath(),
            $"NyxsQuestTracker.TraderAvatarResolverTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        try
        {
            var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var imagePath = IOPath.Combine(tempDirectory, "avatar.png");
            File.WriteAllBytes(imagePath, imageBytes);

            const string avatarPath = "/files/trader/Test%20Avatar.PNG";
            var traders = new TradersTable();
            var imageRoutes = new ImageRouterService();
            var fileUtil = new FileUtil();
            var resolver = new TraderAvatarResolver(traders, imageRoutes, fileUtil);

            Assert.False(resolver.TryGetAvatarDataUri(TraderId, out _));

            traders[new MongoId(TraderId)] = CreateTrader(avatarPath);
            Assert.False(resolver.TryGetAvatarDataUri(TraderId, out _));

            var routeKey = Uri.UnescapeDataString(fileUtil.StripExtension(avatarPath, true))
                .ToLowerInvariant();
            Assert.Equal("/files/trader/test avatar", routeKey);
            imageRoutes.AddRoute(routeKey, imagePath);

            Assert.True(resolver.TryGetAvatarFilePath(TraderId, out var resolvedPath));
            Assert.Equal(imagePath, resolvedPath);
            Assert.True(resolver.TryGetAvatarDataUri(TraderId, out var dataUri));
            Assert.Equal($"data:image/png;base64,{Convert.ToBase64String(imageBytes)}", dataUri);
        }
        finally
        {
            Directory.Delete(tempDirectory, recursive: true);
        }
    }

    private static Trader CreateTrader(string avatarPath)
        => new()
        {
            Assort = new TraderAssort(),
            Base = new TraderBase { Avatar = avatarPath },
            Dialogue = [],
            QuestAssort = []
        };
}
