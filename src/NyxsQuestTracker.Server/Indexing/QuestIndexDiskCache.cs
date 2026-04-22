using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Server.IO;

namespace NyxsQuestTracker.Server.Indexing;

/// <summary>
/// Persists the built quest index to disk so it can be inspected and compared across runs.
/// </summary>
internal static class QuestIndexDiskCache
{
    private const string ModFolderName = "NyxsQuestTracker";
    private const string DataFolderName = "data";
    private const string IndexFileName = "index.json";
    private const string HashFileName = "index.sha256";

    private static string DataDirPath => ModPathResolver.EnsureDataDirectory();
    private static string IndexPath => Path.Combine(DataDirPath, IndexFileName);
    private static string HashPath => Path.Combine(DataDirPath, HashFileName);

    public static bool TryReadHash(out string? hash)
    {
        hash = null;
        try
        {
            if (!File.Exists(HashPath)) return false;
            var t = File.ReadAllText(HashPath).Trim();
            if (string.IsNullOrWhiteSpace(t)) return false;
            hash = t;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string ComputeSha256Hex(byte[] bytes)
    {
        var h = SHA256.HashData(bytes);
        var sb = new StringBuilder(h.Length * 2);
        foreach (var b in h)
        {
            sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static bool WriteIfChanged(byte[] indexUtf8, string hashHex)
    {
        Directory.CreateDirectory(DataDirPath);

        // If the hash file exists and matches, keep the current files.
        if (TryReadHash(out var existing) && string.Equals(existing, hashHex, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var tmp = IndexPath + ".tmp";
        File.WriteAllBytes(tmp, indexUtf8);
        File.Copy(tmp, IndexPath, overwrite: true);
        File.Delete(tmp);

        File.WriteAllText(HashPath, hashHex + Environment.NewLine);

        return true;
    }

    public static (string indexPath, string hashPath) GetPaths() => (IndexPath, HashPath);
}
