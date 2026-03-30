using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Status;
using SptQuest = SPTarkov.Server.Core.Models.Eft.Common.Tables.Quest;

namespace NyxsQuestTracker.Server.Indexing;

internal sealed class QuestDefinitionProjector
{
    private readonly QuestIndexBuilder _owner;

    public QuestDefinitionProjector(QuestIndexBuilder owner)
    {
        _owner = owner;
    }

    public QuestDefinitionBuildModel? Project(
        SptQuest quest,
        string profileSide,
        QuestVisibilityStore.QuestVisibilitySettingsDto visibility,
        SptQuestConfigProvider.QuestConfigSnapshot questConfig,
        QuestIndexDiagnosticsCollector diagnostics,
        int maxValidQuestLevel)
    {
        var questId = quest.Id.ToString();
        var requiredSide = questConfig.TryGetRequiredSideOverride(questId) ?? QuestIndexBuilder.NormalizeRequiredSide(quest.Side);
        if (!QuestIndexBuilder.IsQuestVisibleForProfile(requiredSide, profileSide))
        {
            return null;
        }

        var eventCategory = _owner._eventQuestCatalogFile.GetCategory(questId);
        if (eventCategory != EventQuestCategory.None)
        {
            var showCategory = eventCategory switch
            {
                EventQuestCategory.Christmas => visibility.ShowChristmasEventQuests,
                EventQuestCategory.Halloween => visibility.ShowHalloweenEventQuests,
                EventQuestCategory.MortarStrikes => visibility.ShowMortarStrikesEventQuests,
                _ => visibility.ShowAllEventQuests,
            };

            if (!showCategory)
            {
                return null;
            }
        }

        var internalQuestName = quest.QuestName ?? questId;
        var nameLocaleKey = quest.Name ?? quest.QuestName ?? questId;
        var displayQuestName = _owner._displayNameResolver.QuestNameOrId(questId, nameLocaleKey);

        string? dbLocation;
        try { dbLocation = quest.Location; }
        catch { dbLocation = null; }

        string? traderId;
        try { traderId = quest.TraderId.ToString(); }
        catch { traderId = null; }

        var finishConditions = quest.Conditions?.AvailableForFinish ?? [];
        var startConditions = quest.Conditions?.AvailableForStart ?? [];
        var failConditions = quest.Conditions?.Fail ?? [];
        var minLevel = QuestIndexBuilder.ExtractMinLevel(questId, displayQuestName, startConditions, diagnostics.MinLevelAnomalies, maxValidQuestLevel);

        return new QuestDefinitionBuildModel(
            quest,
            questId,
            internalQuestName,
            nameLocaleKey,
            displayQuestName,
            traderId,
            dbLocation,
            requiredSide,
            minLevel,
            startConditions,
            finishConditions,
            failConditions);
    }
}
