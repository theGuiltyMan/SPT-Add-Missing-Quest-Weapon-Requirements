using System.Text.Json;
using AddMissingQuestRequirements.Models;
using AddMissingQuestRequirements.Pipeline.Database;

namespace AddMissingQuestRequirements.Pipeline.Weapon;

/// <summary>
/// Builds the default weapon rule set from a list of weapon-like ancestor node
/// names. For each ancestor A, the factory probes the item database once and
/// emits:
/// <list type="bullet">
/// <item>a {directChildOf:A} rule when A has sub-Nodes between itself and leaf
/// Items (Weapon → AssaultRifle, Knife → OneHandedShortMelee);</item>
/// <item>a literal type=A rule, so the whole category stays one type (Knife,
/// ThrowWeap, Launcher) even when A has sub-Nodes. The firearm root
/// <see cref="FirearmRoot"/> is skipped when it has a subtree: a literal
/// "Weapon" type would cover every firearm and expand any mixed-category
/// condition to all of them.</item>
/// </list>
/// </summary>
public static class DefaultWeaponRuleFactory
{
    /// <summary>BSG's firearm root node; its direct children are the firearm categories.</summary>
    public const string FirearmRoot = "Weapon";

    public static IReadOnlyList<TypeRule> Build(
        IItemDatabase db,
        IReadOnlyList<string> ancestors)
    {
        if (ancestors.Count == 0)
        {
            // No ancestor rules to build, but the property/structural defaults are
            // independent of WeaponLikeAncestors — still surface them.
            return [..DefaultWeaponRules.Rules];
        }

        var hasSubtree = DetectSubtreeAncestors(db, ancestors);

        var rules = new List<TypeRule>(ancestors.Count);
        foreach (var anc in ancestors)
        {
            if (hasSubtree.Contains(anc))
            {
                rules.Add(AncestorRule(anc, $"{{directChildOf:{anc}}}"));
            }

            if (!hasSubtree.Contains(anc) || anc != FirearmRoot)
            {
                rules.Add(AncestorRule(anc, anc));
            }
        }

        // Property/structural defaults independent of ancestors (e.g. BoltAction).
        rules.AddRange(DefaultWeaponRules.Rules);

        return rules;
    }

    private static TypeRule AncestorRule(string ancestor, string type)
    {
        return new TypeRule
        {
            Conditions = new Dictionary<string, JsonElement>
            {
                ["hasAncestor"] = JsonSerializer.SerializeToElement(ancestor),
            },
            Type = type,
        };
    }

    /// <summary>
    /// An ancestor A "has a subtree" iff at least one Item in the DB has A
    /// somewhere in its parent chain AND the Item's direct parent is a Node
    /// whose Name is not A. Equivalently: there is at least one Node between
    /// A and the leaf.
    /// </summary>
    private static HashSet<string> DetectSubtreeAncestors(
        IItemDatabase db,
        IReadOnlyList<string> ancestors)
    {
        var lookup = new HashSet<string>(ancestors);
        var nameById = db.Items.Values.ToDictionary(n => n.Id, n => n.Name);
        var result = new HashSet<string>();

        foreach (var item in db.Items.Values)
        {
            if (item.NodeType != "Item")
            {
                continue;
            }

            var directParentId = item.ParentId;
            if (directParentId is null || !nameById.TryGetValue(directParentId, out var directParentName))
            {
                continue;
            }

            // Walk up from the direct parent. Any ancestor we pass that's
            // in the lookup set AND isn't the direct parent itself has a subtree.
            var cursor = directParentId;
            while (cursor is not null && db.Items.TryGetValue(cursor, out var node))
            {
                if (lookup.Contains(node.Name) && node.Name != directParentName)
                {
                    result.Add(node.Name);
                }
                cursor = node.ParentId;
            }
        }

        return result;
    }
}
