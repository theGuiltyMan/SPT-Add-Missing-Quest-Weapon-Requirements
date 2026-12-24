using AddMissingQuestRequirements.Spt;
using FluentAssertions;

namespace AddMissingQuestRequirements.Tests.Spt;

public class ItemLocaleTests
{
    [Fact]
    public void English_text_wins_over_the_game_language()
    {
        var locale = new ItemLocale(
            new Dictionary<string, string> { ["svd Name"] = "SVDS 7.62x54R sniper rifle" },
            new Dictionary<string, string> { ["svd Name"] = "Снайперская винтовка СВДС 7.62x54R" });

        locale.Get("svd Name").Should().Be("SVDS 7.62x54R sniper rifle");
    }

    [Fact]
    public void Game_language_text_is_used_when_English_has_none()
    {
        var locale = new ItemLocale(
            new Dictionary<string, string> { ["blank Name"] = "" },
            new Dictionary<string, string>
            {
                ["modgun Name"] = "Мод-винтовка",
                ["blank Name"] = "Пусто",
            });

        locale.Get("modgun Name").Should().Be("Мод-винтовка");
        locale.Get("blank Name").Should().Be("Пусто");
    }

    [Fact]
    public void Missing_everywhere_returns_null()
    {
        var locale = new ItemLocale(new Dictionary<string, string>(), new Dictionary<string, string>());

        locale.Get("nothing Name").Should().BeNull();
    }
}
