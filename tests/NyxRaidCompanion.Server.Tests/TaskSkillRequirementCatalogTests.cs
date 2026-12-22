using System.Text.Json;
using NyxRaidCompanion.Server.Skills;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskSkillRequirementCatalogTests
{
    private const string TaskId = "aaaaaaaaaaaaaaaaaaaaaaaa";
    private const string SecondTaskId = "bbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void CatalogReadsTopLevelCounterAndChildrenSkillConditionsFromLiveTemplates()
    {
        var templates = CreateEmptyTemplateTable();
        templates.Quests[new MongoId(TaskId)] = CreateTask(
            TaskId,
            new QuestCondition
            {
                Id = new MongoId("111111111111111111111111"),
                DynamicLocale = false,
                ConditionType = "Skill",
                Target = SingleTarget("Strength"),
                Value = 10d
            },
            new QuestCondition
            {
                Id = new MongoId("222222222222222222222222"),
                DynamicLocale = false,
                ConditionType = "CounterCreator",
                Counter = new QuestConditionCounter
                {
                    Id = "counter",
                    Conditions =
                    [
                        new QuestConditionCounterCondition
                        {
                            Id = new MongoId("333333333333333333333333"),
                            ConditionType = "Skill",
                            Target = SingleTarget("Endurance"),
                            Value = 7d
                        }
                    ]
                },
                ExtensionData = new()
                {
                    ["children"] = ParseJson(
                        """
                        [{"id":"444444444444444444444444","conditionType":"Skill","skillName":"Vitality","skillLevel":"4"}]
                        """)
                }
            });

        var catalog = new TaskSkillRequirementCatalog(templates, CreateJsonUtil());

        var requirements = catalog.LoadAll(out var version);

        Assert.NotEmpty(version);
        Assert.Collection(
            requirements,
            requirement => AssertRequirement(requirement, "Endurance", "333333333333333333333333", 7),
            requirement => AssertRequirement(requirement, "Strength", "111111111111111111111111", 10),
            requirement => AssertRequirement(requirement, "Vitality", "444444444444444444444444", 4));
    }

    [Fact]
    public void CatalogObservesMutationsToTheInjectedTaskTableAndUpdatesItsVersion()
    {
        var templates = CreateEmptyTemplateTable();
        var condition = new QuestCondition
        {
            Id = new MongoId("111111111111111111111111"),
            DynamicLocale = false,
            ConditionType = "Skill",
            Target = SingleTarget("Strength"),
            Value = 10d
        };
        templates.Quests[new MongoId(TaskId)] = CreateTask(TaskId, condition);
        var catalog = new TaskSkillRequirementCatalog(templates, CreateJsonUtil());

        var first = catalog.LoadAll(out var firstVersion);
        condition.Value = 12d;
        var second = catalog.LoadAll(out var secondVersion);
        templates.Quests[new MongoId(SecondTaskId)] = CreateTask(
            SecondTaskId,
            new QuestCondition
            {
                Id = new MongoId("555555555555555555555555"),
                DynamicLocale = false,
                ConditionType = "Skill",
                Target = SingleTarget("Memory"),
                Value = 3d
            });
        var third = catalog.LoadAll(out var thirdVersion);
        var unchanged = catalog.LoadAll(out var unchangedVersion);

        Assert.Equal(10, Assert.Single(first).RequiredLevel);
        Assert.Equal(12, Assert.Single(second).RequiredLevel);
        Assert.NotEqual(firstVersion, secondVersion);
        Assert.Equal(2, third.Count);
        Assert.NotEqual(secondVersion, thirdVersion);
        Assert.Same(third, unchanged);
        Assert.Equal(thirdVersion, unchangedVersion);
    }

    private static void AssertRequirement(
        TaskSkillRequirementCatalogEntry requirement,
        string skillId,
        string objectiveId,
        int requiredLevel)
    {
        Assert.Equal(skillId, requirement.SkillId);
        Assert.Equal(TaskId, requirement.TaskId);
        Assert.Equal(objectiveId, requirement.ObjectiveId);
        Assert.Equal(requiredLevel, requirement.RequiredLevel);
        Assert.Equal("AvailableForStart", requirement.ConditionSection);
    }

    internal static Quest CreateTask(string taskId, params QuestCondition[] conditions)
        => new()
        {
            Id = new MongoId(taskId),
            CanShowNotificationsInGame = false,
            Conditions = new QuestConditionTypes
            {
                Started = [],
                AvailableForStart = [.. conditions],
                AvailableForFinish = [],
                Success = [],
                Fail = []
            },
            Description = string.Empty,
            Name = string.Empty,
            TraderId = new MongoId("666666666666666666666666"),
            Location = "any",
            Image = string.Empty,
            Type = default,
            Restartable = false,
            Side = "Pmc",
            Rewards = [],
            ArenaLocations = [],
            ChangeQuestMessageText = string.Empty,
            CompletePlayerMessage = string.Empty,
            DeclinePlayerMessage = string.Empty,
            FailMessageText = string.Empty,
            GameModes = [],
            InstantComplete = false,
            IsKey = false,
            Note = string.Empty,
            ProgressSource = string.Empty,
            RankingModes = [],
            SecretQuest = false,
            StartedMessageText = string.Empty,
            Status = default,
            SuccessMessageText = string.Empty
        };

    private static ListOrT<string> SingleTarget(string value)
        => new(null!, value);

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
    [Fact]
    public void SkillCatalogReadsListTargets()
    {
        const string id = "68d82af444abe9f4e6f8fbaf";
        var task = TaskSkillRequirementCatalogTests.CreateTask(id, new SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestCondition
        {
            Id = new("111111111111111111111111"),
            DynamicLocale = false,
            ConditionType = "Skill",
            Target = new(["", "Strength"], null!),
            Value = 5d
        });
        var templates = CreateEmptyTemplateTable();
        templates.Quests[new(id)] = task;
        Assert.Equal("Strength", Assert.Single(new TaskSkillRequirementCatalog(templates, CreateJsonUtil()).LoadAll()).SkillId);
    }
}
