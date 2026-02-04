using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Util;

/// <summary>
/// Compatibility extensions for older call sites that use <c>.Contains(key)</c>
/// against <see cref="IReadOnlyDictionary{TKey,TValue}"/>.
/// </summary>
internal static class ReadOnlyDictionaryExtensions
{
    public static bool Contains<TKey, TValue>(this IReadOnlyDictionary<TKey, TValue> dict, TKey key)
        where TKey : notnull
        => dict.ContainsKey(key);
}
