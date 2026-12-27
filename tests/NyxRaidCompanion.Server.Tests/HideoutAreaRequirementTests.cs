using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Skills;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class HideoutAreaRequirementTests
{
    [Theory]
    [InlineData("{\"requiredLevel\":2,\"areaType\":\"Heating\"}")]
    [InlineData("{\"requiredLevel\":2,\"areaType\":5}")]
    public void HideoutRequirementAcceptsAreaNameAndNumber(string json)
    {
        using var document = System.Text.Json.JsonDocument.Parse(json);
        var (locales, names) = CreateNames(CreateTemplates(), []);
        var provider = new ProfileHideoutProgressSnapshotProvider(null!, null!, new HideoutLocaleResolver(locales),
            names, null!, new SkillDisplayNameResolver(names), null!);
        var requirements = provider.EvaluateRequirements(
            [
                new("Area", document.RootElement),
                new("GameVersion", System.Text.Json.JsonSerializer.SerializeToElement(new { gameVersions = new List<string> { "Unheard" } })),
                new("HasItem", System.Text.Json.JsonSerializer.SerializeToElement(new { target = new List<string> { "kit" }, value = 2 })),
                new("PrestigeLevel", System.Text.Json.JsonSerializer.SerializeToElement(new { value = 3 }))
            ],
            new Dictionary<int, (int, bool, long?)> { [5] = (2, false, null) },
            new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int> { ["kit"] = 2 },
            new Dictionary<string, int>(), prestigeLevel: 3, edition: "unheard_edition");
        Assert.Equal(5, requirements[0].AreaType);
        Assert.Equal(4, requirements.Count);
        Assert.All(requirements, requirement => Assert.True(requirement.IsMet));
    }
}
