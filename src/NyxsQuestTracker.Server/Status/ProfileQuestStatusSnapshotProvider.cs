using System;
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Core.Status;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Status;

#pragma warning disable CS1591

[Injectable]
public sealed class ProfileQuestStatusSnapshotProvider
{
    private const string ApiVersion = "1";

    private readonly ProfileHelper _profileHelper;
    private readonly QuestIndexProvider _questIndexProvider;
    private readonly SelectedProfileStore _selection;
    private readonly QuestStatusDeriver _deriver;

    public ProfileQuestStatusSnapshotProvider(
        ProfileHelper profileHelper,
        QuestIndexProvider questIndexProvider,
        SelectedProfileStore selection)
    {
        _profileHelper = profileHelper;
        _questIndexProvider = questIndexProvider;
        _selection = selection;
        _deriver = new QuestStatusDeriver();
    }

    public QuestStatusResponseDto BuildStatusSnapshot(string? requestedProfileId = null)
    {
        var (profileId, nickname, side, level, pmcQuests, traderInfos) = SelectProfileAndGetPmcQuests(requestedProfileId);

        var questStatusById = new Dictionary<string, QuestStatus>(StringComparer.OrdinalIgnoreCase);
        var completedByQuestId = new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var q in pmcQuests)
        {
            // In SPT, QId is typically a non-nullable MongoId-like value type. Avoid null-conditional usage.
            var questId = q.QId.ToString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(questId))
            {
                continue;
            }

            questStatusById[questId] = (QuestStatus)(int)q.Status;

            var completed = (q.CompletedConditions ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            completedByQuestId[questId] = completed;
        }

        // Build the tree snapshot first, then hash only the quest ids/conditions relevant to our index.
        var tree = _questIndexProvider.GetOrBuildTree(forceRebuild: false);
        var indexState = _questIndexProvider.GetIndexBuildStateSnapshot();
        var statusVersion = ComputeStatusVersion(tree, questStatusById, completedByQuestId, indexState.CompletedUtc);

        return _deriver.Derive(
            tree: tree,
            apiVersion: ApiVersion,
            indexVersion: tree.IndexVersion,
            statusVersion: statusVersion,
            generatedAtUtc: DateTimeOffset.UtcNow,
            profileId: profileId,
            profileNickname: nickname,
            profileSide: side,
            profileLevel: level,
            traderInfos: traderInfos,
            questStatusById: questStatusById,
            completedConditionIdsByQuestId: completedByQuestId);
    }

    private (string ProfileId, string Nickname, string Side, int Level, IReadOnlyList<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus> PmcQuests, IReadOnlyList<QuestStatusTraderInfoDto> TraderInfos)
        SelectProfileAndGetPmcQuests(string? requestedProfileId)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return ("", "", "", 0, Array.Empty<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>(), Array.Empty<QuestStatusTraderInfoDto>());
        }

        var preferredId = !string.IsNullOrWhiteSpace(requestedProfileId)
            ? requestedProfileId
            : _selection.TryGetSelectedProfileId();

        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var match = profiles.FirstOrDefault(p => string.Equals(p.Key!.ToString(), preferredId, StringComparison.OrdinalIgnoreCase));
            if (match.Value is not null)
            {
                if (!string.IsNullOrWhiteSpace(requestedProfileId))
                {
                    _selection.SaveSelectedProfileId(match.Key!.ToString());
                }

                var pmc = match.Value!.CharacterData?.PmcData;
                var info = pmc?.Info;
                return (
                    match.Key!.ToString(),
                    info?.Nickname ?? "",
                    info is null ? "" : info.Side.ToString(),
                    info?.Level ?? 0,
                    pmc?.Quests?.ToList() ?? new List<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>(),
                    ExtractTraderInfos(pmc));
            }
        }

        // Deterministic selection: first profile id when sorted.
        var selected = profiles
            .OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase)
            .First();

        var selectedPmc = selected.Value!.CharacterData?.PmcData;
        var selectedInfo = selectedPmc?.Info;
        return (
            selected.Key!.ToString(),
            selectedInfo?.Nickname ?? "",
            selectedInfo is null ? "" : selectedInfo.Side.ToString(),
            selectedInfo?.Level ?? 0,
            selectedPmc?.Quests?.ToList() ?? new List<SPTarkov.Server.Core.Models.Eft.Common.Tables.QuestStatus>(),
            ExtractTraderInfos(selectedPmc));
    }

    private static string ComputeStatusVersion(
        NyxsQuestTracker.Core.Models.QuestTreeIndexResponseDto tree,
        IReadOnlyDictionary<string, QuestStatus> questStatusById,
        IReadOnlyDictionary<string, IReadOnlyCollection<string>> completedByQuestId,
        string? indexCompletedUtc)
    {
        using var sha = SHA256.Create();

        void Add(string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        Add("IDX|");
        Add(indexCompletedUtc ?? string.Empty);
        Add("|");

        // Hash only quests that appear in the current index snapshot (deterministic ordering).
        foreach (var trader in tree.Traders ?? Array.Empty<QuestTreeTraderDto>())
        {
            foreach (var quest in trader.Quests ?? Array.Empty<QuestBranchDto>())
            {
                var questId = quest.QuestId ?? string.Empty;
                if (string.IsNullOrWhiteSpace(questId))
                {
                    continue;
                }

                Add("Q|");
                Add(questId);
                Add("|");

                var status = questStatusById.TryGetValue(questId, out var s) ? s : QuestStatus.Locked;
                Add(((int)status).ToString());
                Add("|");

                if (completedByQuestId.TryGetValue(questId, out var completed) && completed.Count > 0)
                {
                    foreach (var cid in completed.Where(x => !string.IsNullOrWhiteSpace(x)).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        Add(cid);
                        Add(",");
                    }
                }

                Add(";");
            }
        }

        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    private static IReadOnlyList<QuestStatusTraderInfoDto> ExtractTraderInfos(object? pmcData)
    {
        if (pmcData is null)
        {
            return Array.Empty<QuestStatusTraderInfoDto>();
        }

        var tradersInfo = GetPropertyValue(pmcData, "TradersInfo");
        if (tradersInfo is null)
        {
            return Array.Empty<QuestStatusTraderInfoDto>();
        }

        if (tradersInfo is not IEnumerable enumerable)
        {
            return Array.Empty<QuestStatusTraderInfoDto>();
        }

        var results = new List<QuestStatusTraderInfoDto>();

        foreach (var entry in enumerable)
        {
            string? traderId = null;
            object? info = null;

            if (entry is DictionaryEntry dictEntry)
            {
                traderId = dictEntry.Key?.ToString();
                info = dictEntry.Value;
            }
            else
            {
                traderId = GetPropertyValue(entry, "Key")?.ToString();
                info = GetPropertyValue(entry, "Value");
            }

            if (string.IsNullOrWhiteSpace(traderId) || info is null)
            {
                continue;
            }

            results.Add(new QuestStatusTraderInfoDto(
                TraderId: traderId,
                LoyaltyLevel: GetInt(info, "LoyaltyLevel"),
                SalesSum: GetDouble(info, "SalesSum"),
                Standing: GetDouble(info, "Standing"),
                NextResupply: GetLong(info, "NextResupply"),
                Unlocked: GetBool(info, "Unlocked"),
                Disabled: GetBool(info, "Disabled")));
        }

        return results
            .OrderBy(x => x.TraderId, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static object? GetPropertyValue(object? target, string propertyName)
    {
        if (target is null || string.IsNullOrWhiteSpace(propertyName))
        {
            return null;
        }

        var type = target.GetType();
        var prop = type.GetProperty(propertyName);
        if (prop is null)
        {
            prop = type.GetProperty(propertyName, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.IgnoreCase);
        }
        return prop?.GetValue(target);
    }

    private static int GetInt(object target, string propertyName)
    {
        var value = GetPropertyValue(target, propertyName);
        if (value is null)
        {
            return 0;
        }

        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static long GetLong(object target, string propertyName)
    {
        var value = GetPropertyValue(target, propertyName);
        if (value is null)
        {
            return 0;
        }

        return Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static double GetDouble(object target, string propertyName)
    {
        var value = GetPropertyValue(target, propertyName);
        if (value is null)
        {
            return 0;
        }

        return Convert.ToDouble(value, CultureInfo.InvariantCulture);
    }

    private static bool GetBool(object target, string propertyName)
    {
        var value = GetPropertyValue(target, propertyName);
        if (value is null)
        {
            return false;
        }

        return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
    }
}

#pragma warning restore CS1591
