using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxRaidCompanion.Server.Status;


[Injectable(InjectionType.Scoped)]
public sealed class ProfileCatalogProvider
{
    private readonly ProfileHelper _profileHelper;
    private readonly ProfileSelectionService _profileSelection;
    private readonly FikaMatchBridge? _fikaMatchBridge;

    public ProfileCatalogProvider(
        ProfileHelper profileHelper,
        ProfileSelectionService profileSelection,
        FikaMatchBridge? fikaMatchBridge = null)
    {
        _profileHelper = profileHelper;
        _profileSelection = profileSelection;
        _fikaMatchBridge = fikaMatchBridge;
    }

    public RaidBoardProfilesResponseDto Build()
    {
        var profiles = LiveProfileSnapshotRetry.Run(() => _profileHelper.GetProfiles()?.ToArray());
        if (profiles is null || profiles.Length == 0)
        {
            return new RaidBoardProfilesResponseDto(
                SelectedProfileId: string.Empty,
                Profiles: Array.Empty<RaidBoardProfileSummaryDto>());
        }

        var presences = _fikaMatchBridge?.GetAllPresences();
        var summaries = new List<RaidBoardProfileSummaryDto>(profiles.Length);

        foreach (var kvp in profiles)
        {
            if (LiveProfileSnapshotRetry.IsHeadlessProfile(kvp.Value))
            {
                continue;
            }

            var profileId = kvp.Key!.ToString();
            var pmc = kvp.Value?.CharacterData?.PmcData;
            var info = pmc?.Info;

            var nickname = info?.Nickname ?? "";
            var side = info?.Side?.ToString() ?? string.Empty;
            var level = info?.Level ?? 0;

            var isOnline = false;
            string? fikaPresence = null;
            if (presences is { Count: > 0 }
                && (presences.TryGetValue(profileId, out var presence)
                    || (!string.IsNullOrWhiteSpace(nickname) && presences.TryGetValue(nickname, out presence))))
            {
                isOnline = true;
                fikaPresence = presence.Activity;
            }

            summaries.Add(new RaidBoardProfileSummaryDto(
                ProfileId: profileId,
                Nickname: nickname,
                Side: side,
                Level: level,
                IsOnline: isOnline,
                FikaPresence: fikaPresence));
        }

        var ordered = summaries
            .OrderBy(p => p.Nickname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.ProfileId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selected = _profileSelection.ResolveSelected().ProfileId;

        return new RaidBoardProfilesResponseDto(
            SelectedProfileId: selected,
            Profiles: ordered);
    }

}
