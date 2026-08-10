using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxsQuestTracker.Server.Localization;

[Injectable(InjectionType.Singleton)]
public sealed class SptItemTemplateCatalog
{
    private readonly TemplateTable _templates;

    public SptItemTemplateCatalog(TemplateTable templates)
    {
        _templates = templates;
    }

    public bool TryGet(string itemTpl, out ItemTemplateLocaleMetadata metadata)
    {
        metadata = default!;
        var normalized = itemTpl?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || !MongoId.IsValidMongoId(normalized))
        {
            return false;
        }

        if (!_templates.Items.TryGetValue(new MongoId(normalized.ToLowerInvariant()), out var template) || template is null)
        {
            return false;
        }

        var properties = template.Properties;
        metadata = new ItemTemplateLocaleMetadata(
            properties?.Name,
            properties?.ShortName,
            template.Name,
            properties?.QuestItem ?? false,
            properties?.Grids?.Any() == true);

        return true;
    }
}

public sealed record ItemTemplateLocaleMetadata(
    string? Name,
    string? ShortName,
    string? InternalName,
    bool QuestItem,
    bool HasStorageGrid);
