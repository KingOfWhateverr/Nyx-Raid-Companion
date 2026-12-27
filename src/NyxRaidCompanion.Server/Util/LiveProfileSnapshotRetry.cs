using System;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;

namespace NyxRaidCompanion.Server.Util;

// Shared co-op safety helpers:
// 1. Exclude Fika headless host profiles (canonically tagged with MemberCategory.UnitTest in SPT).
// 2. Retry once on transient collection-modified races when reading live PmcData collections
//    while multiple co-op players are actively saving/trading on a shared SPT/Fika server.
internal static class LiveProfileSnapshotRetry
{
    internal static bool IsHeadlessProfile(SptProfile? profile)
        => profile?.CharacterData?.PmcData?.Info?.MemberCategory == MemberCategory.UnitTest;

    internal static T Run<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (InvalidOperationException)
        {
            return action();
        }
    }
}
