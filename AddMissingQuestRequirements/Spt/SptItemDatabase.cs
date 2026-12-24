using System.Text.Json;
using System.Text.Json.Serialization;
using AddMissingQuestRequirements.Pipeline.Database;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Locales;

namespace AddMissingQuestRequirements.Spt;

/// <summary>
/// Adapter over <see cref="TemplateTable"/>'s item table and
/// <see cref="LocaleService"/>'s client-locale dictionary, exposing the shape
/// the pipeline phases expect via <see cref="IItemDatabase"/>.
/// </summary>
/// <remarks>
/// Construction builds a snapshot of the item table — iterating
/// <c>TemplateTable.Items</c> once and mapping every
/// <see cref="TemplateItem"/> to a framework-agnostic <see cref="ItemNode"/>.
/// Item names and descriptions come from the <c>en</c> locale first and the
/// game locale second (see <see cref="ItemLocale"/>), because rules and aliases
/// are written against English names. Quest and condition text follows the game
/// locale. Locale keys follow the game convention:
/// <c>"{id} Name"</c>, <c>"{id} description"</c>, <c>"{questId} name"</c>,
/// <c>"{questId} description"</c>, and bare <c>"{conditionId}"</c>.
/// Quest and condition text comes from the quest's own <c>Localization</c> first,
/// as in the game; SPT's quests have their condition text only there.
/// </remarks>
public sealed class SptItemDatabase : IItemDatabase
{
    // SPT types some props as enums (e.g. ThrowType). items.json holds their names,
    // and rules are written against those, so they must not turn into numbers here.
    private static readonly JsonSerializerOptions PropsOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Dictionary<string, ItemNode> _items;
    private readonly IReadOnlyDictionary<string, string> _locale;
    private readonly ItemLocale _itemLocale;
    private readonly Dictionary<string, string> _questLocale;

    public SptItemDatabase(
        TemplateTable templateTable,
        LocaleService localeService,
        ISptLogger<SptItemDatabase> logger)
    {
        _locale = localeService.GetLocaleDb();
        _itemLocale = new ItemLocale(localeService.GetLocaleDb("en"), _locale);
        _questLocale = BuildQuestLocale(templateTable, localeService.GetDesiredGameLocale());

        var raw = templateTable.Items;

        _items = new Dictionary<string, ItemNode>(raw.Count);

        foreach (var kvp in raw)
        {
            var template = kvp.Value;
            var id = template.Id.ToString();
            _items[id] = new ItemNode
            {
                Id = id,
                Name = template.Name ?? string.Empty,
                ParentId = template.Parent.ToString(),
                NodeType = template.Type ?? string.Empty,
                Props = SerializeProps(template.Properties),
            };
        }

        logger.Debug(
            $"SptItemDatabase loaded {_items.Count} items, {_locale.Count} game-locale keys "
            + $"({localeService.GetDesiredGameLocale()}), {_itemLocale.Count} English keys for item text.");
    }

    public IReadOnlyDictionary<string, ItemNode> Items => _items;

    public string? GetLocaleName(string id)
    {
        return _itemLocale.Get($"{id} Name");
    }

    public string? GetLocaleDescription(string id)
    {
        return _itemLocale.Get($"{id} description");
    }

    public string? GetQuestName(string questId)
    {
        return GetQuestText($"{questId} name");
    }

    public string? GetQuestDescription(string questId)
    {
        return GetQuestText($"{questId} description");
    }

    public string? GetConditionDescription(string conditionId)
    {
        return GetQuestText(conditionId);
    }

    private static Dictionary<string, string> BuildQuestLocale(TemplateTable templateTable, string language)
    {
        var result = new Dictionary<string, string>();
        foreach (var quest in templateTable.Quests.Values)
        {
            // Mod-added quests may ship no text of their own, or English only.
            Dictionary<string, string>? texts = null;
            if (quest.Localization?.TryGetValue(language, out texts) != true)
            {
                quest.Localization?.TryGetValue("en", out texts);
            }

            foreach (var (key, value) in texts ?? [])
            {
                if (!string.IsNullOrEmpty(value))
                {
                    result[key] = value;
                }
            }
        }
        return result;
    }

    private string? GetQuestText(string key)
    {
        return _questLocale.TryGetValue(key, out var value) ? value : Get(key);
    }

    private string? Get(string key)
    {
        return _locale.TryGetValue(key, out var value) ? value : null;
    }

    public static Dictionary<string, JsonElement> SerializeProps(TemplateItemProperties? properties)
    {
        if (properties is null)
        {
            return [];
        }

        var element = JsonSerializer.SerializeToElement(properties, PropsOptions);
        if (element.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var result = new Dictionary<string, JsonElement>();
        foreach (var prop in element.EnumerateObject())
        {
            result[prop.Name] = prop.Value.Clone();
        }
        return result;
    }
}
