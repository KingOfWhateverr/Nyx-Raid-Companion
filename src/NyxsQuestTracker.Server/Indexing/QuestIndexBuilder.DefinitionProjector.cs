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

    public QuestDefinitionBuildModel Project(
        SptQuest quest,
        SptQuestConfigProvider.QuestConfigSnapshot questConfig,
        QuestIndexDiagnosticsCollector diagnostics,
        int maxValidQuestLevel)
    {
        var questId = quest.Id.ToString();
        var requiredSide = questConfig.TryGetRequiredSideOverride(questId) ?? QuestIndexBuilder.NormalizeRequiredSide(quest.Side);

        var legacyQuestName = QuestIndexBuilder.TryGetLegacyQuestName(quest);
        var internalQuestName = legacyQuestName ?? quest.Name ?? quest.TemplateId ?? questId;
        var nameLocaleKey = quest.Name ?? legacyQuestName ?? questId;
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
