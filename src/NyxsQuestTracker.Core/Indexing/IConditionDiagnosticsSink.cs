using System.Text.Json;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Optional hook used by the condition flattener to report condition node shapes.
/// <para>
/// This interface intentionally uses <see cref="JsonElement"/> so implementations can extract
/// whatever diagnostic data they need (e.g. key names and value kinds) without the flattener
/// having to understand every condition schema.
/// </para>
/// </summary>
public interface IConditionDiagnosticsSink
{
    /// <summary>
    /// Called for each condition node visited by the flattener.
    /// </summary>
    /// <param name="node">The JSON node representing the condition.</param>
    /// <param name="conditionType">The condition's <c>conditionType</c> string, or a placeholder value.</param>
    void Observe(JsonElement node, string conditionType);
}
