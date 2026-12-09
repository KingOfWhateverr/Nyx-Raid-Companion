using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Web.Controllers;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardControllerRouteTests
{
    [Fact]
    public void MvcControllersExposeTheQuestBoardRouteContractWithoutDuplicates()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(QuestBoardUiController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var actionProvider = serviceProvider.GetRequiredService<IActionDescriptorCollectionProvider>();
        var controllerNamespace = typeof(QuestBoardUiController).Namespace;

        var actual = actionProvider.ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(action => string.Equals(action.ControllerTypeInfo.Namespace, controllerNamespace, StringComparison.Ordinal))
            .SelectMany(ExpandRoutes)
            .ToList();

        var expected = new[]
        {
            "GET /questboard",
            "GET /questboard/api/meta",
            "GET /questboard/assets/app.css",
            "GET /questboard/assets/app.js",
            "GET /questboard/assets/map-banner/{mapId}",
            "GET /questboard/assets/trader-avatar/{traderId}",
            "GET /questboard/css/site.css",
            "GET /questboard/js/{asset}",
            "GET /questboard/ping",
            "GET /questboard/api/admin/rebuild/status",
            "POST /questboard/api/admin/rebuild",
            "GET /questboard/api/hideout",
            "GET /questboard/api/hideout/version",
            "GET /questboard/api/index",
            "GET /questboard/api/items",
            "GET /questboard/api/items/version",
            "POST /questboard/api/index",
            "GET /questboard/api/profiles",
            "GET /questboard/api/settings/locale",
            "POST /questboard/api/settings/locale",
            "GET /questboard/api/settings/pins",
            "POST /questboard/api/settings/pins",
            "POST /questboard/api/settings/profile",
            "GET /questboard/api/settings/quest-visibility",
            "POST /questboard/api/settings/quest-visibility",
            "GET /questboard/api/skills",
            "GET /questboard/api/skills/version",
            "GET /questboard/api/status",
            "GET /questboard/api/status/version",
            "GET /questboard/api/v1/index",
            "POST /questboard/api/v1/index",
            "GET /questboard/debug/location-hints",
            "POST /questboard/debug/location-hints",
            "GET /questboard/debug/raw-quest-db",
            "POST /questboard/debug/raw-quest-db"
        };

        Assert.Equal(actual.Count, actual.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            expected.OrderBy(route => route, StringComparer.Ordinal),
            actual.OrderBy(route => route, StringComparer.Ordinal));
    }

    private static IEnumerable<string> ExpandRoutes(ControllerActionDescriptor action)
    {
        var template = action.AttributeRouteInfo?.Template?.Trim('/');
        Assert.False(string.IsNullOrWhiteSpace(template));

        var methods = action.ActionConstraints?
            .OfType<HttpMethodActionConstraint>()
            .SelectMany(constraint => constraint.HttpMethods)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.NotNull(methods);
        Assert.NotEmpty(methods);

        return methods.Select(method => $"{method.ToUpperInvariant()} /{template}");
    }
}
