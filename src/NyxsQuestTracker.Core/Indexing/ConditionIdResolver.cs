using System;
using System.Globalization;
using System.Text.Json;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Resolves stable condition identifiers from raw quest condition JSON.
/// </summary>
/// <remarks>
/// EFT quest condition objects contain a stable identifier under the <c>id</c> field.
/// Some debug/derived shapes may also expose <c>_id</c> or typed sub-object ids.
/// Nyx's Quest Tracker treats the raw quest DB as authoritative and therefore does not
/// synthesize identifiers when missing.
/// </remarks>
public static class ConditionIdResolver
{
    /// <summary>
    /// Indicates where a resolved condition identifier was sourced from.
    /// </summary>
    public enum IdSource
    {
        /// <summary>Identifier was parsed from the condition's <c>id</c> field.</summary>
        Id,
        /// <summary>Identifier was parsed from the condition's <c>_id</c> field.</summary>
        MongoId,
        /// <summary>Identifier was parsed from a typed sub-object (e.g. <c>{conditionType}.id</c>).</summary>
        TypedSubId,
        /// <summary>Identifier was parsed from a <c>counter.id</c> field under a <c>CounterCreator</c> container.</summary>
        CounterId,
    }

    /// <summary>
    /// Result of resolving a condition identifier.
    /// </summary>
    public readonly struct Resolved
    {
        /// <summary>Creates a resolved identifier result.</summary>
        public Resolved(string conditionId, string? raw, IdSource source, bool isSynthetic)
        {
            ConditionId = conditionId;
            Raw = raw;
            Source = source;
            IsSynthetic = isSynthetic;
        }

        /// <summary>Resolved condition GUID in canonical <c>D</c> format.</summary>
        public string ConditionId { get; }

        /// <summary>
        /// Raw token that produced <see cref="ConditionId"/> (may be <c>null</c> when derived from structured content).
        /// </summary>
        public string? Raw { get; }

        /// <summary>Where the identifier was sourced from.</summary>
        public IdSource Source { get; }

        /// <summary>True when the identifier was synthesized deterministically.</summary>
        public bool IsSynthetic { get; }
    }

    /// <summary>
    /// Resolves the condition identifier for the given condition JSON node.
    /// </summary>
    /// <param name="node">Raw condition JSON object.</param>
    /// <param name="conditionType">Condition type string (used for typed sub-id lookup).</param>
    /// <returns>A resolved identifier plus diagnostics about its origin.</returns>
    public static Resolved Resolve(JsonElement node, string conditionType)
    {
        // 1) Preferred: "id". Historically this was a GUID, but newer quest content frequently uses
        //    Mongo-style ObjectIds (24-hex) or other stable strings.
        //    Structural relationships (parentId + visibilityConditions.target) reference these raw ids,
        //    so we must preserve them verbatim when present.
        var raw = TryGetScalarString(node, "id");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            return new Resolved(conditionId: NormalizeId(raw), raw: raw, source: IdSource.Id, isSynthetic: false);
        }

        // 2) Alternate: "_id" (sometimes present in DB exports / debug shapes).
        raw = TryGetScalarString(node, "_id");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            return new Resolved(conditionId: NormalizeId(raw), raw: raw, source: IdSource.MongoId, isSynthetic: false);
        }

        // 3) Typed sub-object id: {conditionTypeCamel}.id
        var camel = ToCamelCase(conditionType);
        if (!string.IsNullOrEmpty(camel) && node.TryGetProperty(camel, out var typed) && typed.ValueKind == JsonValueKind.Object)
        {
            raw = TryGetScalarString(typed, "id");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return new Resolved(conditionId: NormalizeId(raw), raw: raw, source: IdSource.TypedSubId, isSynthetic: false);
            }
        }

        // 3b) CounterCreator wrapper: counter.id (container concept; leaves still need identity)
        if (node.TryGetProperty("counter", out var counter) && counter.ValueKind == JsonValueKind.Object)
        {
            raw = TryGetScalarString(counter, "id");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return new Resolved(conditionId: NormalizeId(raw), raw: raw, source: IdSource.CounterId, isSynthetic: false);
            }
        }

        throw new QuestDataBoundsException(
            message: $"Quest condition is missing required 'id' (conditionType='{conditionType}').",
            conditionType: conditionType,
            path: null,
            rawJsonExcerpt: node.ValueKind == JsonValueKind.Object ? node.GetRawText() : node.GetRawText());
    }

    private static string NormalizeId(string raw)
    {
        // Preserve non-GUID ids verbatim (trim only). Many quest condition ids are Mongo ObjectIds.
        // For GUIDs, normalize to "D" format to avoid case/format drift.
        var t = raw.Trim();
        return Guid.TryParse(t, out var g) ? g.ToString("D") : t;
    }

    // NOTE: No synthetic ID creation. If the DB violates the invariant "every condition has an id",
    // we fail fast.

    private static string ToCamelCase(string s)
    {
        if (string.IsNullOrEmpty(s))
        {
            return s;
        }

        if (s.Length == 1)
        {
            return s.ToLowerInvariant();
        }

        return char.ToLowerInvariant(s[0]) + s.Substring(1);
    }

    private static string? TryGetScalarString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!obj.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.TryGetInt64(out var l) ? l.ToString(CultureInfo.InvariantCulture) : value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }
}
