using System;
using System.Globalization;
using System.Text.Json;

namespace NyxsQuestTracker.Core.Indexing;

// The raw quest DB is authoritative for condition ids.
// If an id is missing, fail fast instead of inventing one and drifting from parent/visibility references.
public static class ConditionIdResolver
{
    public enum IdSource
    {
        Id,
        MongoId,
        TypedSubId,
        CounterId,
    }

    public readonly struct Resolved
    {
        public Resolved(string conditionId, string? raw, IdSource source, bool isSynthetic)
        {
            ConditionId = conditionId;
            Raw = raw;
            Source = source;
            IsSynthetic = isSynthetic;
        }

        public string ConditionId { get; }

        public string? Raw { get; }

        public IdSource Source { get; }

        public bool IsSynthetic { get; }
    }

    public static Resolved Resolve(JsonElement node, string conditionType)
    {
        // 1) Preferred: "id". Historically this was a GUID, but newer quest content frequently uses
        //    Mongo-style ObjectIds (24-hex) or other stable strings. Structural relationships such as
        //    parentId and visibilityConditions.target reference these raw ids, so preserve them verbatim.
        var raw = TryGetScalarString(node, "id");
        if (!string.IsNullOrWhiteSpace(raw))
        {
            return new Resolved(conditionId: NormalizeId(raw), raw: raw, source: IdSource.Id, isSynthetic: false);
        }

        // 2) Alternate: "_id" (seen in some DB exports and debug shapes).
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

        // 3b) CounterCreator wrapper: counter.id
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

    // NOTE: No synthetic ID creation. Missing ids are treated as invalid quest data.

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
