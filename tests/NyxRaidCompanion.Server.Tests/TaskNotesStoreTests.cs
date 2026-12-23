using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using Xunit;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class TaskNotesStoreTests
{
    private const string ProfileAId = "111111111111111111111111";
    private const string ProfileBId = "222222222222222222222222";

    [Fact]
    public void TaskNotesStoreBacksUpCorruptFileAndSurvivesTransientExclusiveFileLockWithoutDataLoss()
    {
        var tempDir = Directory.CreateTempSubdirectory("nrc-a-store-");
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        try
        {
            // 1) Corrupt notes.json creates a .corrupt.*.bak backup before any overwrite.
            var corruptPath = IOPath.Combine(tempDir.FullName, "corrupt-notes.json");
            File.WriteAllText(corruptPath, "{not-valid-json");

            var corruptStore = new TaskNotesStore(corruptPath, logger);
            Assert.Throws<IOException>(() => corruptStore.GetNotes(ProfileAId));

            corruptStore.SetNote(ProfileAId, "task-recovered", "Fresh note");
            var backups = Directory.GetFiles(tempDir.FullName, "corrupt-notes.json.corrupt.*.bak");
            var backupPath = Assert.Single(backups);
            Assert.Equal("{not-valid-json", File.ReadAllText(backupPath));
            Assert.Equal("Fresh note", new TaskNotesStore(corruptPath, logger).GetNotes(ProfileAId)["task-recovered"]);

            // 2) Transient locked file read (FileShare.None) does NOT latch empty state or overwrite other profiles' notes.
            var lockedPath = IOPath.Combine(tempDir.FullName, "locked-notes.json");
            var seedStore = new TaskNotesStore(lockedPath, logger);
            seedStore.SetNote(ProfileAId, "task-a", "Preserve Alpha");

            long ticks = 0;
            var readerWriterStore = new TaskNotesStore(lockedPath, logger, () => ticks);
            using (var exclusiveLock = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => readerWriterStore.GetNotes(ProfileAId));
                Assert.Throws<IOException>(() => readerWriterStore.SetNote(ProfileBId, "task-b", "Attempt while locked"));
            }

            ticks = 4_999;
            Assert.Throws<IOException>(() => readerWriterStore.GetNotes(ProfileAId));
            ticks = 5_000;
            Assert.Equal("Preserve Alpha", readerWriterStore.GetNotes(ProfileAId)["task-a"]);
            readerWriterStore.SetNote(ProfileBId, "task-b", "Saved Bravo");

            var verifiedDiskStore = new TaskNotesStore(lockedPath, logger);
            Assert.Equal("Preserve Alpha", verifiedDiskStore.GetNotes(ProfileAId)["task-a"]);
            Assert.Equal("Saved Bravo", verifiedDiskStore.GetNotes(ProfileBId)["task-b"]);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
