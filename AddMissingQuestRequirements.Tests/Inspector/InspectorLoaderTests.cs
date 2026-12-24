using AddMissingQuestRequirements.Inspector;
using FluentAssertions;

namespace AddMissingQuestRequirements.Tests.Inspector;

public sealed class InspectorLoaderTests
{
    [Fact]
    public void Other_mod_folders_merge_after_the_main_config_without_touching_disk()
    {
        using var fx = new InspectorFixture();
        File.WriteAllText(Path.Combine(fx.ConfigPath, "MissingQuestWeapons", "WeaponOverrides.jsonc"), """
            { "version": 2, "manualTypeOverrides": { "w1": "FromMain" } }
            """);

        var container = Path.Combine(fx.RootDir, "mods");
        var otherMqw = Path.Combine(container, "OtherMod", "MissingQuestWeapons");
        Directory.CreateDirectory(otherMqw);
        // Legacy v0 weapon file: the server would migrate and rewrite it; the Inspector must not.
        var legacyPath = Path.Combine(otherMqw, "OverriddenWeapons.jsonc");
        File.WriteAllText(legacyPath, """
            { "Override": { "w1": "FromOther", "w2": "FromOther" } }
            """);
        File.WriteAllText(Path.Combine(otherMqw, "AttachmentOverrides.jsonc"), """
            {
                "version": 2,
                "customTypeRules": [{ "type": "all_silencers", "conditions": { "hasAncestor": "Silencer" } }]
            }
            """);
        var filesBefore = Directory.GetFiles(otherMqw).Order().ToList();
        var legacyBefore = File.ReadAllBytes(legacyPath);

        var loaded = InspectorLoader.Load(
            new InspectorConfig
            {
                ExportedDbPath = fx.DbPath,
                MainConfigPath = fx.ConfigPath,
                OtherModConfigPaths = [container],
                OutputReportPath = fx.Config.OutputReportPath,
            },
            fx.Logger);

        // Main config loads first, so under the default IGNORE its w1 wins.
        loaded.Settings.ManualTypeOverrides.Should().Contain("w1", "FromMain").And.Contain("w2", "FromOther");
        loaded.Settings.AttachmentTypeRules.Select(r => r.Type).Should().Equal("all_silencers");
        Directory.GetFiles(otherMqw).Order().Should().Equal(filesBefore);
        File.ReadAllBytes(legacyPath).Should().Equal(legacyBefore);
    }

    [Fact]
    public void Quest_text_from_the_quest_itself_wins_over_the_global_locale()
    {
        // SPT 5.0 keeps condition text only in the quest's own `localization` block.
        // Values copied from One-Way Ticket in the 5.0.0 quests.json.
        using var fx = new InspectorFixture();
        File.WriteAllText(Path.Combine(fx.DbPath, "quests.json"), """
            {
                "5a03153686f77442d90e2171": {
                    "_id": "5a03153686f77442d90e2171",
                    "conditions": {},
                    "localization": {
                        "en": {
                            "5a03153686f77442d90e2171 name": "One-Way Ticket",
                            "5c9a17c686f7747dbe2da3c1": "Eliminate any target with headshots using a Steyr AUG on Factory"
                        }
                    }
                }
            }
            """);
        File.WriteAllText(Path.Combine(fx.DbPath, "locale_en.json"), """
            {
                "5a03153686f77442d90e2171 name": "Stale global name",
                "5a03153686f77442d90e2171 description": "Global description"
            }
            """);

        var loaded = InspectorLoader.Load(fx.Config, fx.Logger);

        loaded.ItemDb.GetConditionDescription("5c9a17c686f7747dbe2da3c1")
            .Should().Be("Eliminate any target with headshots using a Steyr AUG on Factory");
        loaded.ItemDb.GetQuestName("5a03153686f77442d90e2171").Should().Be("One-Way Ticket");
        loaded.ItemDb.GetQuestDescription("5a03153686f77442d90e2171").Should().Be("Global description");
    }
}
