using AddMissingQuestRequirements.Models;
using AddMissingQuestRequirements.Pipeline.Attachment;
using AddMissingQuestRequirements.Pipeline.Database;
using AddMissingQuestRequirements.Pipeline.Quest;
using AddMissingQuestRequirements.Pipeline.Weapon;
using AddMissingQuestRequirements.Reporting;
using AddMissingQuestRequirements.Util;
using FluentAssertions;

namespace AddMissingQuestRequirements.Tests.Reporting;

/// <summary>
/// The report's <c>MatchedType</c> must name the type <see cref="WeaponArrayExpander"/>
/// expanded the condition to, or nothing when it did not type-expand.
/// </summary>
public class MatchedTypeTests
{
    // Pistol = {p1, p2}; SMG = {s1}. "ghost" is not in the DB.
    private static CategorizationResult MakeCat()
    {
        return new CategorizationResult
        {
            WeaponTypes = new Dictionary<string, IReadOnlySet<string>>
            {
                ["Pistol"] = new HashSet<string> { "p1", "p2" },
                ["SMG"] = new HashSet<string> { "s1" },
            },
            WeaponToType = new Dictionary<string, IReadOnlySet<string>>
            {
                ["p1"] = new HashSet<string> { "Pistol" },
                ["p2"] = new HashSet<string> { "Pistol" },
                ["s1"] = new HashSet<string> { "SMG" },
            },
            CanBeUsedAs = new Dictionary<string, IReadOnlySet<string>>(),
            WeaponToCaliber = new Dictionary<string, string>(),
            KnownItemIds = new HashSet<string> { "p1", "p2", "s1" },
        };
    }

    private static ConditionResult BuildCondition(
        List<string> weapons,
        ModConfig config,
        HashSet<string>? excludedQuests = null)
    {
        var cat = MakeCat();
        var condition = new ConditionNode
        {
            Id = "c1",
            ConditionType = "CounterCreator",
            Weapon = [..weapons],
        };
        var questDb = new InMemoryQuestDatabase([new QuestNode { Id = "q1", Conditions = [condition] }]);
        var prePatch = new Dictionary<ConditionNode, List<string>> { [condition] = [..weapons] };
        var settings = new OverriddenSettings { Config = config, ExcludedQuests = excludedQuests ?? [] };

        new QuestPatcher(
                [new WeaponArrayExpander(new TypeSelector(), NullNameResolver.Instance)],
                NullNameResolver.Instance)
            .Patch(questDb, settings, cat, NullModLogger.Instance);

        var result = ReportBuilder.Build(
            settings,
            config,
            new InMemoryItemDatabase([]),
            questDb,
            prePatch,
            new Dictionary<ConditionNode, (List<List<string>> Incl, List<List<string>> Excl)>(),
            cat,
            new AttachmentCategorizationResult
            {
                AttachmentTypes = new Dictionary<string, IReadOnlySet<string>>(),
                AttachmentToType = new Dictionary<string, IReadOnlySet<string>>(),
                CanBeUsedAs = new Dictionary<string, IReadOnlySet<string>>(),
                KnownItemIds = new HashSet<string>(),
            });

        return result.Quests.Single().Conditions.Single();
    }

    [Fact]
    public void No_matched_type_when_only_a_best_candidate_exists_and_it_is_disabled()
    {
        var c = BuildCondition(["p1", "p2", "s1"], new ModConfig { BestCandidateExpansion = false });

        c.After.Select(w => w.Id).Should().BeEquivalentTo(["p1", "p2", "s1"], because: "nothing expanded");
        c.MatchedType.Should().BeNull();
        c.NextBestType.Should().BeNull();
    }

    [Fact]
    public void Matched_type_is_the_best_candidate_when_best_candidate_expansion_is_on()
    {
        var c = BuildCondition(["p1", "p2", "s1"], new ModConfig { BestCandidateExpansion = true });

        c.MatchedType.Should().Be("Pistol");
        c.NextBestType.Should().BeNull();
    }

    [Fact]
    public void Unknown_ids_are_set_aside_before_matching()
    {
        // Only one categorized weapon remains, so the expander does not type-expand.
        var c = BuildCondition(["p1", "ghost"], new ModConfig { BestCandidateExpansion = true });

        c.MatchedType.Should().BeNull();
    }

    [Fact]
    public void Unknown_ids_do_not_block_a_full_type_match()
    {
        var c = BuildCondition(["p1", "p2", "ghost"], new ModConfig { BestCandidateExpansion = false });

        c.MatchedType.Should().Be("Pistol");
    }

    [Fact]
    public void No_matched_type_for_an_excluded_quest()
    {
        var c = BuildCondition(["p1", "p2"], new ModConfig(), excludedQuests: ["q1"]);

        c.After.Select(w => w.Id).Should().BeEquivalentTo(["p1", "p2"], because: "the patcher skips excluded quests");
        c.MatchedType.Should().BeNull();
    }
}
