# Changelog

## 4.0.0

**Breaking**
- Requires SPT 5.0.x. SPT 4.1 users stay on 3.0.0.

**Fixes**
- Knives and throwables are again grouped as `Knife` and `ThrowWeap` on SPT 5.0, so melee and grenade quests accept modded knives and grenades. The new SPT 5.0 sub-categories (`OneHandedShortMelee`, `OneHandedLongMelee`, `TwoHandedMelee`, `VolumetricThrowWeapon`) are types too.
- Updated the shipped quest overrides for SPT 5.0's new weapon requirements. One-Way Ticket accepts only Steyr AUGs and The Punisher - Part 4 only SVD and TKPD rifles, modded versions included. The old override for The Tarkov Import is gone.
- Added the `AUG` and `TKPD` weapon types. Balancing - Part 1 now accepts only Steyr AUGs.
- These quests no longer accept weapons their text rules out: Best Job in the World, Dangerous Props, Gendarmerie - Mall Cop, Grenadier, Peacekeeping Mission, Secret Message, Silent Caliber, The Punisher - Part 1, Wet Job - Part 1 and Part 6, Worst Job in the World.
- District Patrol accepts the VSK-94 again. Hunting Trip and The Tarkov Shooter - Part 6 also accept the MP-18.
- Akimbo, Demonstration Model, Stirrup, The Art of Explosion and The Punisher - Part 5 now accept matching modded weapons.
- Bolt-action quests no longer accept modded semi-automatic rifles that are tagged as sniper rifles.
- Modded suppressors count for The Tarkov Shooter - Part 6 and modded night and thermal scopes for Connections Up North. The Tarkov Shooter - Part 1 (iron sights) now rejects every scope and red dot, modded ones included.
- Revolver shotguns and revolver grenade launchers no longer count as pistols. If you keep your old `config.jsonc`, remove `"Revolver": "Pistol"` from `parentTypes`.
- Added the weapon types `AA-12`, `cal_762x51`, `DMR_762x51`, `AR_DMR_762x51`, `frag_grenade` and `signal_device`. The `AR-15` type now includes the M16 and no longer includes the SR-25 and SIG MCX, and `AK-74` no longer includes the AKS-74U. The SAG AK-545 now counts only as `AK-74` and the SAG AK-545 Short only as `AKS-74U`.
- The debug report and the Inspector show quest and condition descriptions again on SPT 5.0.
- `excludedItems` and `excludedWeaponTypes` in `config.jsonc` now work: the mod never adds those weapons to a quest. Quests that already list them keep them. If you have old values in these settings, check that you still want them.
- The debug report and the Inspector show a condition's matched type only when the mod actually expanded it to that type.
- Added the attachment types `ThermalScope` and `NightVisionScope`. Quests that list several thermal scopes now accept every thermal scope, modded ones included, and the same goes for night vision scopes. Night vision and thermal goggles are not added. Quests that list specific stocks, handguards, mounts, magazines, barrels, pistol grips or receivers still accept only those.
- Servers running in a language other than English now give quests the same weapons and attachments as English ones. The debug report and the Inspector show item names in English; quest text stays in the game's language.

## 3.0.0

**Breaking**
- Requires SPT 4.1.x. Built against `SPTarkov.*` 4.1.2 on .NET 10. SPT 4.0 users stay on 2.3.0.
- The release zip now unpacks to `SPT_Runtime/user/mods/GuiltyMan-AddMissingQuestRequirements/` (SPT 4.1 layout).
- Override folders now load in a fixed order: this mod's own folder first, then the others alphabetically. Under the default `IGNORE` the shipped settings win; override packs that change shipped settings must set `overrideBehaviour` to `MERGE` or `REPLACE`.

**Fixes**
- A broken override file from another mod (invalid JSON, misspelled `overrideBehaviour`) is now skipped with a warning naming the file, instead of stopping all quest patching.
- `overrideBehaviour: IGNORE` (the default) now adds new items to `excludedQuests`, `aliasNameStripWords`, `aliasNameExcludeWeapons` and `customTypeRules` instead of discarding the file's whole list.
- Inspector: results now match the live server (attachment `customTypeRules`, folder order, file migrations). It still never writes to your config files.
- Inspector `ExportConfigPath`: the export now keeps every `config.jsonc` field, every quest override entry and attachment `customTypeRules`, and uses the current file versions. With several override folders, a re-imported export can resolve some conditions differently.
- `AttachmentOverrides.jsonc` is now expected at version 2, matching the shipped file. Existing files need no change.
- Quest override entries now merge per condition. Several entries for the same quest, one per condition, all apply. `IGNORE` applies only to conditions no earlier entry covered; `REPLACE`, `MERGE` and `DELETE` act on exactly the conditions they list. An empty `conditions` list covers every condition.
- The `AK` weapon type no longer includes the Akula push dagger, the Bofors Ak5 rifles or the AK-50.
- Mod-added quests with several kill conditions, each needing a different weapon, now accept only that condition's weapons.
- Two quests with bundled overrides (20 gauge / 23x75 weapons, Mosin rifles) accepted no weapon at all. They now accept the intended weapons.
- Override packs can now add weapons to quest conditions that require one specific weapon; the shipped config no longer blocks them.

**Internal**
- Ported to the SPT 4.1 server API: `IOnLoad.OnLoadAsync`, `IModMetadata`, and injected `TemplateTable` in place of `DatabaseServer`. No behaviour change in categorization or quest patching.

## 2.3.0

**Fixes**
- Override item IDs are now matched case-insensitively against the item database and folded to the DB's canonical casing. Miscased IDs (e.g. uppercase Massivesoft template IDs) in `manualTypeOverrides`, `canBeUsedAs`, and quest `includedWeapons` / `excludedWeapons` / `includedMods` / `excludedMods` previously no-opped silently; they now work and are written back into quests with the correct casing.

**Added**
- Code-level default rule tags every bolt-action rifle under the `SniperRifle` node (`_props.BoltAction == true`) as `BoltActionSniperRifle`, removing the need for per-weapon manual overrides. Guarded by `hasAncestor: SniperRifle` so the bolt-action TOZ-106 shotgun is not mistagged. Both the SPT loader and the Inspector inherit the rule via `DefaultWeaponRuleFactory`.

## 2.2.0

**Added**
- `applyToManualOverrides` boolean on `TypeRule` (default `false`). When `true`, a non-core rule (`nameContains` / `nameMatches` / `pathMatches` / `descriptionMatches`) merges its type into items that have a `manualTypeOverrides` entry instead of being suppressed. Lets mod authors define grouping rules (e.g. an "HK" name-match) that stack with per-item structural overrides.

## 2.0.4

**Fixes**
- Quest overrides using `"expansionMode": 2` with `includedWeapons` now actually add those weapons. Affected many entries in the shipped config and user patches — they silently did nothing before.
- Conflicting override modes from different mods now resolve correctly when merging.

**Inspector report**
- Manually-blacklisted quests and quests with nothing to expand are now flagged separately from real no-ops.
- Quests tab filter: pick any combination of `Blacklisted` / `No eligible` / `Noop` / `Expanded`. Defaults to showing only expanded quests.

## 2.0.3

- Quest override resolver matches outer CounterCreator wrapper id, not just the inner sub-condition id.
- Mods-side override fields (`modsExpansionMode`, `includedMods`, `excludedMods`) preserved through merge.

## 2.0.2

- Loader runs after TraderRegistration so other mods' quests are visible to the patcher.
