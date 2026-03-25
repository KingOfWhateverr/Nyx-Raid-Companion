using System.Collections.Generic;
using System.Linq;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestPrerequisiteExtractor
{
    private readonly QuestIndexBuilder _owner;

    public QuestPrerequisiteExtractor(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestPrerequisiteBuildModel Extract(QuestDefinitionBuildModel definition, Dictionary<string, int> unknownConditionTypes)
    {
        var links = _owner.ExtractQuestLinks(definition.QuestId, definition.StartConditions.Cast<object?>().ToList(), definition.FailConditions, unknownConditionTypes);
        var (acceptDelayMinSeconds, acceptDelayMaxSeconds) = _owner.ExtractAcceptDelaySecondsRange(definition.QuestId, definition.StartConditions.Cast<object?>().ToList(), unknownConditionTypes);
        return new QuestPrerequisiteBuildModel(links, acceptDelayMinSeconds, acceptDelayMaxSeconds);
    }
}
