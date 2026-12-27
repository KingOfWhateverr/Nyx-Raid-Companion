using System.Diagnostics;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Prestige;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using Path = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class AssetContainmentSecurityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ImageLookupsRejectLinkedDirectoriesAndAncestors(bool nested)
    {
        using var temp = new TempTestDirectory();
        var root = Directory.CreateDirectory(temp.FilePath("images")).FullName;
        var outside = Directory.CreateDirectory(temp.FilePath("outside")).FullName;
        var link = Path.Combine(root, "link");
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe", @"/d /c mklink /J images\link outside")
            {
                WorkingDirectory = temp.FullName,
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var process = Process.Start(start)!;
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link, outside);
        Assert.True(File.GetAttributes(link).HasFlag(FileAttributes.ReparsePoint));
        var relative = nested ? Path.Combine("link", "nested") : "link";
        var dir = Path.Combine(root, relative);
        if (nested) Directory.CreateDirectory(Path.Combine(outside, "nested"));
        var path = Path.Combine(dir, "test.png");
        File.WriteAllBytes(Path.Combine(outside, nested ? "nested" : "", "test.png"), [1]);
        Assert.True(File.Exists(path));
        var routes = new ImageRouterService();
        routes.AddRoute("/files/test", path);
        var files = new FileUtil();
        Assert.Null(ImageAssetPathResolver.GetValidatedRoutedImage(path));
        Assert.Null(ImageAssetPathResolver.ResolveRoute(routes, files, "/files/test.png", null));
        Assert.Null(ImageAssetPathResolver.GetContainedImage(path, root));
        Assert.Null(new SptImageFiles(routes, files, root).GetDiskFile(relative, "test.png"));
    }

    [Fact]
    public void PrestigeRejectsTraversalEvenWithMatchingFileName()
    {
        using var temp = new TempTestDirectory();
        var directory = Directory.CreateDirectory(temp.FilePath("images/prestige")).FullName;
        File.WriteAllBytes(temp.FilePath("secret.png"), [1]);
        File.WriteAllBytes(Path.Combine(directory, "secret.png"), [2]);
        var templates = CatalogFixtures.CreateTemplates(new SPTarkov.Server.Core.Models.Eft.Common.Tables.Prestige
        {
            Elements = [new PrestigeElement { Id = "tier", Image = "/files/prestige/../../secret.png" }]
        });
        var resolver = new PrestigeIconResolver(templates, new ImageRouterService(), new FileUtil(), directory);
        Assert.False(resolver.TryGetIconFilePath("tier", out var path));
        Assert.Null(path);
    }

    [Theory]
    [InlineData("../../escape.png", false)]
    [InlineData("/files/banners/escape.png", true)]
    public void BannerPathsMustBeSafe(string path, bool valid)
    {
        using var temp = new TempTestDirectory();
        Directory.CreateDirectory(temp.FilePath("images/banners"));
        File.WriteAllBytes(temp.FilePath("escape.png"), [1]);
        File.WriteAllBytes(temp.FilePath("images/banners/escape.png"), [2]);
        var location = new Location { Base = Activator.CreateInstance<LocationBase>() with { Id = "bigmap", Banners = [new() { Id = "aaaaaaaaaaaaaaaaaaaaaaaa", Picture = new() { Path = path } }] } };
        var table = MapFixtures.CreateLocationTable(bigmap: location);
        Assert.Equal(valid, RaidBoardUiMetadataHelper.TryResolveMapBannerAsset("bigmap", out var asset, table, temp.FullName));
        Assert.Equal(valid, asset is not null);
    }
}
