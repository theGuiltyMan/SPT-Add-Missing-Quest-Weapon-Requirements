namespace AddMissingQuestRequirements.Spt;

/// <summary>
/// Item text lookup that prefers English and falls back to the game's language.
/// </summary>
/// <remarks>
/// The shipped <c>nameMatches</c> / <c>nameContains</c> / <c>descriptionMatches</c>
/// rules and the short-name aliasing are written against English names, so item
/// text must not follow the server's game locale. Items with no English text
/// (a mod that ships only one translation) still get the game-language text.
/// </remarks>
public sealed class ItemLocale
{
    private readonly IReadOnlyDictionary<string, string> _english;
    private readonly IReadOnlyDictionary<string, string> _game;

    public ItemLocale(IReadOnlyDictionary<string, string> english, IReadOnlyDictionary<string, string> game)
    {
        _english = english;
        _game = game;
    }

    public int Count => _english.Count;

    public string? Get(string key)
    {
        if (_english.TryGetValue(key, out var english) && !string.IsNullOrEmpty(english))
        {
            return english;
        }
        return _game.TryGetValue(key, out var game) ? game : null;
    }
}
