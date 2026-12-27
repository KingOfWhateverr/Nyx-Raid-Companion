using System;
using System.IO;
using System.Text;

namespace NyxRaidCompanion.Server.IO;

// Flush a sibling temp file before the atomic rename so a crash during the write
// leaves the previous file intact. Keeping both paths on one volume avoids a copy.
internal static class AtomicFileWriter
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(encoderShouldEmitUTF8Identifier: false);

    public static void WriteAllText(string path, string contents, bool overwrite = true)
    {
        ArgumentNullException.ThrowIfNull(contents);
        WriteAllBytes(path, Utf8WithoutBom.GetBytes(contents), overwrite);
    }

    public static void WriteAllBytes(string path, ReadOnlySpan<byte> contents, bool overwrite = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var destinationPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destinationPath)
            ?? throw new InvalidOperationException($"Cannot resolve the parent directory for '{path}'.");
        Directory.CreateDirectory(directory);

        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(destinationPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough))
            {
                stream.Write(contents);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, destinationPath, overwrite);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Preserve the original write failure.
            }
        }
    }
}
