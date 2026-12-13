using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class QuestPrerequisiteExtractor
{
    private readonly QuestIndexBuilder _owner;

    public QuestPrerequisiteExtractor(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestPrerequisiteBuildModel Extract(
        QuestDefinitionBuildModel definition,
        Dictionary<string, int> unknownConditionTypes,
        IReadOnlyList<JsonElement>? serializedStartConditions = null)
    {
        return new QuestConditionTreeScanner(_owner).ExtractPrerequisites(
            definition.QuestId,
            serializedStartConditions,
            definition.StartConditions.Cast<object?>().ToList(),
            definition.FailConditions,
            unknownConditionTypes);
    }
}
