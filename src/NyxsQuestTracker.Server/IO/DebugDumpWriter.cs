using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace NyxsQuestTracker.Server.IO;

/// <summary>
/// Writes debug payloads to disk under the mod's <c>debug/</c> directory.
/// </summary>
internal static class DebugDumpWriter
{
    public static async Task<string> WriteJsonAsync(string fileStem, object payload, JsonSerializerOptions jsonOptions)
    {
        if (string.IsNullOrWhiteSpace(fileStem))
        {
            fileStem = "dump";
        }

        var debugDir = ModPathResolver.EnsureDebugDirectory();
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "Z";
        var safeStem = SanitizeFileStem(fileStem);
        var fileName = $"{safeStem}_{stamp}.json";
        var filePath = Path.Combine(debugDir, fileName);

        var json = JsonSerializer.Serialize(payload, jsonOptions);
        await File.WriteAllTextAsync(filePath, json, Encoding.UTF8);
        return filePath;
    }

    private static string SanitizeFileStem(string value)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(value.Length);

        foreach (var ch in value)
        {
            sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        var s = sb.ToString();
        return string.IsNullOrWhiteSpace(s) ? "dump" : s;
    }
}
