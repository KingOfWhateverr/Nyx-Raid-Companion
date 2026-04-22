using System.Text.Json;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Optional hook used by the condition flattener to report condition node shapes.
/// </summary>
/// <remarks>
/// <see cref="JsonElement"/> is passed through directly so implementations can inspect whatever
/// diagnostics they need without forcing the flattener to understand every condition schema.
/// </remarks>
public interface IConditionDiagnosticsSink
{
    /// <summary>
    /// Called for each condition node visited by the flattener.
    /// </summary>
    /// <param name="node">The JSON node representing the condition.</param>
    /// <param name="conditionType">The condition's <c>conditionType</c> string, or a placeholder value.</param>
    void Observe(JsonElement node, string conditionType);
}
