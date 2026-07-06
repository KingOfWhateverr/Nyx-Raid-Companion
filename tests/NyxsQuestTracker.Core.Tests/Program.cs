using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Status;

namespace NyxsQuestTracker.Core.Tests;

internal static class Program
{
    public static int Main()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("ConditionIdResolver preserves raw condition ids", ConditionIdResolverTests.PreservesRawConditionIds),
            ("ConditionIdResolver supports fallback id shapes", ConditionIdResolverTests.SupportsFallbackIdShapes),
            ("ConditionIdResolver fails when ids are missing", ConditionIdResolverTests.FailsWhenIdsAreMissing),
            ("ConditionFlattener keeps CounterCreator location and count hints", ConditionFlattenerTests.KeepsCounterCreatorHints),
            ("MapIdentityRegistry resolves common aliases and order", MapIdentityRegistryTests.ResolvesAliasesAndOrder),
            ("QuestStatusDeriver applies started progress", QuestStatusDeriverTests.AppliesStartedProgress),
            ("QuestStatusDeriver supports fixture projections", QuestStatusDeriverTests.SupportsFixtureProjections),
            ("QuestStatusDeriver applies completed condition ids", QuestStatusDeriverTests.AppliesCompletedConditionIds),
            ("QuestStatusDeriver pairs find and handover objectives", QuestStatusDeriverTests.PairsFindAndHandoverObjectives),
        };

        var failed = 0;
        foreach (var (name, test) in tests)
        {
            try
            {
                test();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}");
                Console.Error.WriteLine(ex);
            }
        }

        return failed == 0 ? 0 : 1;
    }
}

internal static class ConditionIdResolverTests
{
    public static void PreservesRawConditionIds()
    {
        using var doc = JsonDocument.Parse("""
            {
              "id": "  5967379186f77463860dadd6  ",
              "conditionType": "Kills"
            }
            """);

        var resolved = ConditionIdResolver.Resolve(doc.RootElement, "Kills");

        AssertEx.Equal("5967379186f77463860dadd6", resolved.ConditionId);
        AssertEx.Equal(ConditionIdResolver.IdSource.Id, resolved.Source);
        AssertEx.False(resolved.IsSynthetic);
    }

    public static void SupportsFallbackIdShapes()
    {
        using var mongoDoc = JsonDocument.Parse("""
            {
              "_id": "mongo-condition",
              "conditionType": "FindItem"
            }
            """);
        var fromMongo = ConditionIdResolver.Resolve(mongoDoc.RootElement, "FindItem");
        AssertEx.Equal("mongo-condition", fromMongo.ConditionId);
        AssertEx.Equal(ConditionIdResolver.IdSource.MongoId, fromMongo.Source);

        using var typedDoc = JsonDocument.Parse("""
            {
              "conditionType": "Skill",
              "skill": {
                "id": "typed-skill-condition"
              }
            }
            """);
        var fromTyped = ConditionIdResolver.Resolve(typedDoc.RootElement, "Skill");
        AssertEx.Equal("typed-skill-condition", fromTyped.ConditionId);
        AssertEx.Equal(ConditionIdResolver.IdSource.TypedSubId, fromTyped.Source);

        using var counterDoc = JsonDocument.Parse("""
            {
              "conditionType": "CounterCreator",
              "counter": {
                "id": "counter-condition"
              }
            }
            """);
        var fromCounter = ConditionIdResolver.Resolve(counterDoc.RootElement, "CounterCreator");
        AssertEx.Equal("counter-condition", fromCounter.ConditionId);
        AssertEx.Equal(ConditionIdResolver.IdSource.CounterId, fromCounter.Source);
    }

    public static void FailsWhenIdsAreMissing()
    {
        using var doc = JsonDocument.Parse("""
            {
              "conditionType": "FindItem",
              "target": ["tpl-a"],
              "value": 1
            }
            """);

        AssertEx.Throws<QuestDataBoundsException>(() => ConditionIdResolver.Resolve(doc.RootElement, "FindItem"));
    }
}

internal static class ConditionFlattenerTests
{
    public static void KeepsCounterCreatorHints()
    {
        using var doc = JsonDocument.Parse(TestData.ReadFixture("condition-countercreator-kills.json"));
        var roots = doc.RootElement.EnumerateArray().ToList();
        var unknownTypes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        var objectives = ConditionFlattener.BuildObjectives(roots, unknownTypes);

        AssertEx.Equal(1, objectives.Count);
        AssertEx.Equal("root-kill", objectives[0].RootConditionId);
        AssertEx.Equal(1, objectives[0].Leaves.Count);

        var leaf = objectives[0].Leaves[0];
        AssertEx.Equal("root-kill", leaf.ConditionId);
        AssertEx.Equal("Kills", leaf.ConditionType);
        AssertEx.Equal<int?>(5, leaf.RequiredCount);
        AssertEx.Equal("bigmap", leaf.LocationId);
        AssertEx.Contains("pmcBot", leaf.BotRoles ?? Array.Empty<string>());
    }
}

internal static class MapIdentityRegistryTests
{
    public static void ResolvesAliasesAndOrder()
    {
        AssertEx.Equal("bigmap", MapIdentityRegistry.TryResolveCanonicalId("Customs"));
        AssertEx.Equal("sandbox", MapIdentityRegistry.TryResolveCanonicalId("ground zero"));
        AssertEx.Equal("laboratory", MapIdentityRegistry.TryResolveCanonicalId("5b0fc42d86f7744a585f9105"));
        AssertEx.Equal("Sandbox", MapIdentityRegistry.TryGetLocaleKey("sandbox"));
        AssertEx.True(MapIdentityRegistry.GetUiOrderIndex("customs") < MapIdentityRegistry.GetUiOrderIndex("woods"));
        AssertEx.Equal(int.MaxValue, MapIdentityRegistry.GetUiOrderIndex("not-a-map"));
    }
}

internal static class QuestStatusDeriverTests
{
    private static readonly IReadOnlyCollection<string> CompletedVisitConditionIds = new[] { "condition-visit" };
    private static readonly IReadOnlyCollection<string> CompletedHandoverConditionIds = new[] { "condition-hand" };

    public static void AppliesStartedProgress()
    {
        var projection = ProjectionWithSingleObjective("quest-a", "quest-a.kill", "condition-kill", "Kills", 5);
        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 2
            });

        var objective = result.Quests.Single().Objectives.Single();
        AssertEx.Equal(ObjectiveProgressState.InProgress, objective.State);
        AssertEx.NotNull(objective.Progress);
        AssertEx.Equal(2, objective.Progress!.Current);
        AssertEx.Equal(5, objective.Progress.Required);
        AssertEx.Equal(40, objective.Progress.Percent);
    }


    public static void SupportsFixtureProjections()
    {
        var projection = JsonSerializer.Deserialize<QuestStatusProjection>(
            TestData.ReadFixture("status-projection.small.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        AssertEx.NotNull(projection);

        var result = QuestStatusDeriver.Derive(
            projection!,
            apiVersion: "1",
            statusVersion: "status-fixture",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase),
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-kill"] = 5
            });

        var objective = result.Quests.Single().Objectives.Single();
        AssertEx.Equal(ObjectiveProgressState.Complete, objective.State);
        AssertEx.Equal(100, objective.Progress!.Percent);
    }

    public static void AppliesCompletedConditionIds()
    {
        var projection = ProjectionWithSingleObjective("quest-a", "quest-a.visit", "condition-visit", "VisitPlace", 0);
        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Locked
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = CompletedVisitConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));

        AssertEx.Equal(ObjectiveProgressState.Complete, result.Quests.Single().Objectives.Single().State);
    }

    public static void PairsFindAndHandoverObjectives()
    {
        var projection = new QuestStatusProjection(
            IndexVersion: "index-a",
            Quests: new[]
            {
                new QuestStatusProjectionQuest(
                    QuestId: "quest-a",
                    Objectives: new[]
                    {
                        new QuestStatusProjectionObjective("quest-a.find", "condition-find", "FindItem", 3),
                        new QuestStatusProjectionObjective("quest-a.find.handover", "condition-hand", "HandoverItem", 3)
                    })
            },
            QuestCount: 1,
            ObjectiveCount: 2);

        var result = QuestStatusDeriver.Derive(
            projection,
            apiVersion: "1",
            statusVersion: "status-a",
            generatedAtUtc: DateTimeOffset.UnixEpoch,
            profileId: "profile-a",
            profileNickname: "nyx",
            profileSide: "Bear",
            profileLevel: 12,
            traderInfos: Array.Empty<QuestStatusTraderInfoDto>(),
            questStatusById: new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = QuestStatus.Started
            },
            completedConditionIdsByQuestId: new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["quest-a"] = CompletedHandoverConditionIds
            },
            taskConditionCounterByConditionId: new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["condition-find"] = 1,
                ["condition-hand"] = 3
            });

        var objectives = result.Quests.Single().Objectives;
        var find = objectives.Single(o => o.ConditionId == "condition-find");
        var handover = objectives.Single(o => o.ConditionId == "condition-hand");

        AssertEx.Equal(ObjectiveProgressState.Complete, find.State);
        AssertEx.Null(find.Progress);
        AssertEx.Equal(ObjectiveProgressState.Complete, handover.State);
    }

    private static QuestStatusProjection ProjectionWithSingleObjective(
        string questId,
        string objectiveId,
        string conditionId,
        string questType,
        int requiredCount)
        => new(
            IndexVersion: "index-a",
            Quests: new[]
            {
                new QuestStatusProjectionQuest(
                    QuestId: questId,
                    Objectives: new[]
                    {
                        new QuestStatusProjectionObjective(objectiveId, conditionId, questType, requiredCount)
                    })
            },
            QuestCount: 1,
            ObjectiveCount: 1);
}

internal static class TestData
{
    public static string ReadFixture(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "fixtures", name);
            if (File.Exists(candidate))
            {
                return File.ReadAllText(candidate);
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Fixture not found: {name}");
    }
}

internal static class AssertEx
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message ?? "Expected condition to be true.");
        }
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition)
        {
            throw new InvalidOperationException(message ?? "Expected condition to be false.");
        }
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Expected '{expected}', got '{actual}'.");
        }
    }

    public static void Contains<T>(T expected, IEnumerable<T> values)
    {
        if (!values.Contains(expected))
        {
            throw new InvalidOperationException($"Expected collection to contain '{expected}'.");
        }
    }

    public static void NotNull<T>(T? value)
        where T : class
    {
        if (value is null)
        {
            throw new InvalidOperationException("Expected value to be non-null.");
        }
    }

    public static void Null<T>(T? value)
        where T : class
    {
        if (value is not null)
        {
            throw new InvalidOperationException("Expected value to be null.");
        }
    }

    public static void Throws<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected exception of type {typeof(TException).Name}.");
    }
}
