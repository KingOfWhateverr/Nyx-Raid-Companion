using System;
using System.Text;
using NyxsQuestTracker.Core.Hashing;
using Xunit;

namespace NyxsQuestTracker.Core.Tests;

public sealed class QuestBoardVersionsAndSha256Tests
{
    [Fact]
    public void QuestBoardVersionsExposeUnifiedApiVersionAndSchemas()
    {
        Assert.Equal("1.0.0", QuestBoardVersions.ApiVersion);
        Assert.Equal("1.0.0", QuestBoardVersions.IndexParserRevision);
        Assert.Equal(1, QuestBoardVersions.Schemas.Pins);
        Assert.Equal(2, QuestBoardVersions.Schemas.QuestVisibility);
        Assert.Equal(1, QuestBoardVersions.Schemas.Locale);
        Assert.Equal(1, QuestBoardVersions.Schemas.ProfileSelection);
        Assert.Equal(1, QuestBoardVersions.Schemas.RuntimeSettings);
        Assert.Equal(3, QuestBoardVersions.Schemas.EventQuestsCatalog);
        Assert.Equal(1, QuestBoardVersions.Schemas.QuestMapOverrides);
    }

    [Fact]
    public void Sha256HexMatchesStandardLowercaseVectors()
    {
        Assert.Equal(
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            Sha256Hex.Compute(string.Empty));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.Compute("abc"));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.Compute(Encoding.UTF8.GetBytes("abc")));
        Assert.Equal(
            "ba7816bf8f01cfea",
            Sha256Hex.ComputePrefix(Encoding.UTF8.GetBytes("abc"), 16));
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            Sha256Hex.ComputePrefix(Encoding.UTF8.GetBytes("abc"), 128));
    }
}
