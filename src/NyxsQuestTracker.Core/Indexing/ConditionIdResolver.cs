using System;
using System.Text.Json;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Resolves stable condition identifiers from raw quest condition JSON.
/// </summary>
/// <remarks>
/// EFT quest condition objects usually contain a GUID under the <c>id</c> field.
/// Some content (especially nested/derived shapes) may omit <c>id</c> or use alternative
/// fields such as <c>_id</c> or typed sub-objects. When no parseable GUID exists, this
/// resolver synthesizes a deterministic GUID to keep objective identity stable and sortable.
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
        /// <summary>Identifier was synthesized deterministically when no parseable GUID existed.</summary>
        Synthesized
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
    /// <param name="conditionType">Condition type string (used for typed sub-id lookup and synthesis).</param>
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

        // 4) Fallback: synthesize a deterministic GUID so every leaf has a unique stable identifier.
        // This prevents ObjectiveId collisions while still allowing us to flag/diagnose the synthetic origin.
        // Use the best available raw token first; then fall back to the node raw JSON.
        var fallbackToken =
            TryGetScalarString(node, "id") ??
            TryGetScalarString(node, "_id") ??
            (node.TryGetProperty("counter", out var c) && c.ValueKind == JsonValueKind.Object ? TryGetScalarString(c, "id") : null) ??
            node.GetRawText();

        var synthesized = CreateDeterministicGuid($"{conditionType}|{fallbackToken}");
        return new Resolved(conditionId: synthesized, raw: fallbackToken, source: IdSource.Synthesized, isSynthetic: true);
    }

    private static string NormalizeId(string raw)
    {
        // Preserve non-GUID ids verbatim (trim only). Many quest condition ids are Mongo ObjectIds.
        // For GUIDs, normalize to "D" format to avoid case/format drift.
        var t = raw.Trim();
        return Guid.TryParse(t, out var g) ? g.ToString("D") : t;
    }

    private static string CreateDeterministicGuid(string input)
    {
        // Use a deterministic hash (MD5) mapped into GUID bytes. Determinism is the goal here, not cryptographic strength.
        using var md5 = System.Security.Cryptography.MD5.Create();
        var bytes = md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes($"NyxsQuestTracker|{input}"));
        return new Guid(bytes).ToString("D");
    }

    private static bool TryParseGuid(string? s, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(s))
        {
            return false;
        }

        if (!Guid.TryParse(s, out var g))
        {
            return false;
        }

        normalized = g.ToString("D");
        return true;
    }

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
            JsonValueKind.Number => value.TryGetInt64(out var l) ? l.ToString() : value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }
}