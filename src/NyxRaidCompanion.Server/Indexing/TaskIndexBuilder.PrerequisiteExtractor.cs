using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace NyxRaidCompanion.Server.Indexing;

internal sealed class TaskPrerequisiteExtractor
{
    private readonly TaskIndexBuilder _owner;

    public TaskPrerequisiteExtractor(TaskIndexBuilder owner)
    {
        _owner = owner;
    }

    public TaskPrerequisiteBuildModel Extract(
        TaskDefinitionBuildModel definition,
        Dictionary<string, int> unknownConditionTypes,
        IReadOnlyList<JsonElement>? serializedStartConditions = null)
    {
        return new TaskConditionTreeScanner(_owner).ExtractPrerequisites(
            definition.TaskId,
            serializedStartConditions,
            definition.StartConditions.Cast<object?>().ToList(),
            definition.FailConditions,
            unknownConditionTypes);
    }
}
