using System;
using System.IO;
using System.Text;
using Xunit;

namespace NyxsQuestTracker.RendererTests;

internal static class SnapshotAssert
{
    private static readonly string BaselineDir =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Baselines"));

    public static void Match(string snapshotName, string actual)
    {
        if (snapshotName is null) throw new ArgumentNullException(nameof(snapshotName));

        // Normalize for cross-platform consistency.
        actual ??= string.Empty;
        actual = actual.Replace("\r\n", "\n");

        Directory.CreateDirectory(BaselineDir);

        var baselinePath = Path.Combine(BaselineDir, snapshotName + ".html");

        var update = string.Equals(
            Environment.GetEnvironmentVariable("NYX_QUESTBOARD_UPDATE_BASELINES"),
            "1",
            StringComparison.OrdinalIgnoreCase);

        // In update mode, always write the baseline (create or overwrite) and return.
        if (update)
        {
            File.WriteAllText(baselinePath, actual, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        if (!File.Exists(baselinePath))
        {
            // Write a candidate to make it easy to adopt intentionally.
            File.WriteAllText(
                baselinePath + ".candidate",
                actual,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            Assert.Fail(
                "Snapshot baseline missing: " + baselinePath + "\n" +
                "A candidate was written to: " + baselinePath + ".candidate\n" +
                "To adopt, copy the candidate to the baseline file or re-run with NYX_QUESTBOARD_UPDATE_BASELINES=1.");
        }

        var expected = File.ReadAllText(baselinePath, Encoding.UTF8).Replace("\r\n", "\n");

        if (string.Equals(expected, actual, StringComparison.Ordinal))
        {
            return;
        }

        Assert.Fail(BuildDiffMessage(snapshotName, expected, actual));
    }

    private static string BuildDiffMessage(string snapshotName, string expected, string actual)
    {
        var max = Math.Min(expected.Length, actual.Length);
        var idx = 0;

        for (; idx < max; idx++)
        {
            if (expected[idx] != actual[idx])
            {
                break;
            }
        }

        const int context = 180;

        var expStart = Math.Max(0, idx - context);
        var actStart = Math.Max(0, idx - context);

        var expLen = Math.Min(expected.Length - expStart, context * 2);
        var actLen = Math.Min(actual.Length - actStart, context * 2);

        var expSlice = expected.Substring(expStart, expLen);
        var actSlice = actual.Substring(actStart, actLen);

        return
            "Snapshot mismatch: " + snapshotName + "\n" +
            "First difference index: " + idx + "\n\n" +
            "--- Expected (context) ---\n" + expSlice + "\n\n" +
            "--- Actual (context) ---\n" + actSlice + "\n";
    }
}
