using AddMissingQuestRequirements.Models;
using AddMissingQuestRequirements.Pipeline.Quest;
using AddMissingQuestRequirements.Pipeline.Shared;
using AddMissingQuestRequirements.Util;

namespace AddMissingQuestRequirements.Pipeline.Weapon;

/// <summary>
/// Expands the <c>weapon</c> array of a CounterCreator condition using the weapon
/// categorizer output. Delegates shared bucket step to <see cref="GroupExpander"/>;
/// keeps weapon-specific logic: type expansion with caliber filter, best-candidate
/// fallback, <see cref="ExpansionMode"/>, include/exclude from overrides,
/// canBeUsedAs aliases with type-name resolution, and side-bucket reattach.
/// </summary>
public sealed class WeaponArrayExpander : IConditionExpander
{
    private readonly TypeSelector _typeSelector;
    private readonly INameResolver _nameResolver;

    public WeaponArrayExpander(TypeSelector typeSelector, INameResolver nameResolver)
    {
        _typeSelector = typeSelector;
        _nameResolver = nameResolver;
    }

    public void Expand(
        ConditionNode condition,
        QuestOverrideEntry? overrideEntry,
        CategorizationResult categorization,
        ModConfig config,
        IModLogger logger)
    {
        if (condition.Weapon.Count == 0)
        {
            return;
        }

        var mode = overrideEntry?.ExpansionMode ?? ExpansionMode.Auto;

        // ── Step 1: bucket + log (shared) ────────────────────────────────────
        var buckets = GroupExpander.BucketAndLog(
            condition.Weapon, categorization, config.UnknownWeaponHandling,
            logger, condition.Id, "weapon", _nameResolver);

        // ── Step 2: type expansion on categorized bucket (weapon-specific) ──
        var weapons = new List<string>(buckets.Categorized);

        var choice = SelectExpansionType(buckets.Categorized, mode, categorization, config, _typeSelector);

        if (choice is { OutlierId: null })
        {
            weapons = ExpandToType(choice.Type, condition.WeaponCaliber, categorization);
        }
        else if (choice is not null)
        {
            logger.Info(
                $"No common weapon type — expanding as '{choice.Type}' " +
                $"(outlier: '{_nameResolver.FormatItem(choice.OutlierId!)}').");

            weapons = ExpandToType(choice.Type, condition.WeaponCaliber, categorization);

            // Remove the outlier — it was not covered by the best candidate type
            weapons.Remove(choice.OutlierId!);
        }

        // ── Step 3: included weapons additions ───────────────────────────────
        // NoExpansion: whitelist additions suppressed; only canBeUsedAs applied.
        // WhitelistOnly: list cleared, then replaced by includedWeapons exclusively.
        if (mode == ExpansionMode.WhitelistOnly)
        {
            weapons.Clear();
        }

        var seen = weapons.ToHashSet();

        if (overrideEntry is not null)
        {
            foreach (var entry in overrideEntry.IncludedWeapons)
            {
                AddResolved(entry, weapons, seen, categorization);
            }
        }

        // ── Step 4: excluded weapons → excludeSet (weapon-specific) ──────────
        // Excludes are applied BEFORE aliases so the alias step can still
        // re-introduce an ID; GroupExpander.ApplyAliasesAndReattach filters
        // the alias/reattach output by excludeSet so the final list is clean.
        var excludeSet = new HashSet<string>();
        if (overrideEntry is not null && overrideEntry.ExcludedWeapons.Count > 0)
        {
            foreach (var entry in overrideEntry.ExcludedWeapons)
            {
                if (categorization.WeaponTypes.TryGetValue(entry, out var members))
                {
                    excludeSet.UnionWith(members);
                }
                else
                {
                    excludeSet.Add(entry);
                }
            }

            weapons.RemoveAll(id => excludeSet.Contains(id));
        }

        // ── Step 5: aliases (with type-name resolution) + reattach (shared) ──
        // Globally excluded weapons are dropped on both sides of the alias step: before,
        // so they don't pull in their own aliases; after, so no alias adds them.
        var original = condition.Weapon.ToHashSet();
        var blocked = RemoveGloballyExcluded(weapons, original, categorization);

        weapons = GroupExpander.ApplyAliasesAndReattach(
            weapons, buckets, categorization, excludeSet);

        blocked += RemoveGloballyExcluded(weapons, original, categorization);

        // An empty weapon list means "no weapon requirement", so exclusions must not cause one.
        if (weapons.Count == 0 && blocked > 0)
        {
            logger.Warning(
                $"weapon: condition '{condition.Id}' left unchanged — excludedItems / excludedWeaponTypes "
                + "would leave it without any weapon.");
            return;
        }

        // ── Write back in-place ───────────────────────────────────────────────
        condition.Weapon.Clear();

        foreach (var id in weapons)
        {
            condition.Weapon.Add(id);
        }
    }

    /// <summary>
    /// The type a condition's <c>weapon</c> list is expanded to, with <see cref="ExpansionChoice.OutlierId"/>
    /// set when it is a best-candidate expansion; <c>null</c> when the list is not type-expanded.
    /// Uncategorized and unknown IDs are set aside first. The debug report calls this too,
    /// so its matched type is always the one the expander used.
    /// </summary>
    public static ExpansionChoice? SelectExpansionType(
        IReadOnlyList<string> weapons,
        ExpansionMode mode,
        CategorizationResult categorization,
        ModConfig config,
        TypeSelector typeSelector)
    {
        if (mode != ExpansionMode.Auto)
        {
            return null;
        }

        var categorized = weapons.Where(id => categorization.WeaponToType.ContainsKey(id)).ToList();
        if (categorized.Count < 2)
        {
            return null;
        }

        var selection = typeSelector.Select(
            categorized,
            categorization.WeaponToType,
            categorization.WeaponTypes,
            config.ParentTypes);

        if (selection.BestType is not null)
        {
            return new ExpansionChoice(selection.BestType, null);
        }

        if (config.BestCandidateExpansion && selection.BestCandidate is not null)
        {
            return new ExpansionChoice(selection.BestCandidate, selection.OutlierId);
        }

        return null;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Removes globally excluded weapons the condition did not already list.
    /// Returns the number removed.
    /// </summary>
    private static int RemoveGloballyExcluded(
        List<string> weapons,
        HashSet<string> original,
        CategorizationResult categorization)
    {
        return weapons.RemoveAll(id =>
            categorization.ExcludedWeapons.Contains(id) && !original.Contains(id));
    }

    private static List<string> ExpandToType(
        string typeName,
        IReadOnlyList<string> caliberFilter,
        CategorizationResult categorization)
    {
        if (!categorization.WeaponTypes.TryGetValue(typeName, out var typeMembers))
        {
            return [];
        }

        if (caliberFilter.Count == 0)
        {
            return [..typeMembers];
        }

        // Normalise display strings (e.g. "5.56x45") to SPT ammoCaliber IDs
        // (e.g. "Caliber556x45NATO") before building the filter set.
        // Tokens already in CaliberXXX form, or otherwise unknown, pass through unchanged.
        var caliberSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in caliberFilter)
        {
            caliberSet.Add(CaliberNormalizer.ToSpt(raw));
        }

        var result = new List<string>();

        foreach (var id in typeMembers)
        {
            if (categorization.WeaponToCaliber.TryGetValue(id, out var caliber) &&
                caliberSet.Contains(caliber))
            {
                result.Add(id);
            }
            else if (!categorization.WeaponToCaliber.ContainsKey(id))
            {
                // No caliber info — include conservatively
                result.Add(id);
            }
        }

        return result;
    }

    private static void AddResolved(
        string entry,
        List<string> target,
        HashSet<string> seen,
        CategorizationResult categorization)
    {
        if (categorization.WeaponTypes.TryGetValue(entry, out var members))
        {
            foreach (var id in members)
            {
                if (seen.Add(id))
                {
                    target.Add(id);
                }
            }
        }
        else if (seen.Add(entry))
        {
            target.Add(entry);
        }
    }
}

/// <summary>The type a weapon list is expanded to; <see cref="OutlierId"/> is set for a best-candidate expansion.</summary>
public sealed record ExpansionChoice(string Type, string? OutlierId);
