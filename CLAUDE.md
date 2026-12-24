# CLAUDE.md

Guidance for AI coding assistants (Claude Code, GitHub Copilot, etc.) working in this repository. Human contributors should read `README.md` first, then `CONTRIBUTING.md`.

## Project Overview

**AddMissingQuestRequirements** is a C# server-side mod for SPT 5.0. At server startup it scans every installed mod for a `MissingQuestWeapons/` config folder, categorizes every weapon and attachment in the SPT item database by type, and rewrites quest conditions that list specific weapon IDs so they also accept every modded weapon of the same type. The same pipeline runs via a standalone **Inspector** CLI for offline iteration against an exported DB slice.

Ancestry: a rewrite of an upstream TypeScript mod of the same name. The C# version inherits the TS design's behavioural rules (see §Key Behavioural Rules) and extends them (see §Improvements).

## External references

These live outside this repo; use them when you need ground truth:

- **SPT server source + example mods**: a local checkout of `spt-server-csharp`. The most relevant examples for the DI / IOnLoad hook are `14AfterDBLoadHook`, `5ReadCustomJsonConfig`, and `11RegisterClassesInDI`.
- **SPT database templates**: `spt-server-csharp/Libraries/SPTarkov.Server.Assets/SPT_Data/database/templates/`.
  - `items.json` — full item database (weapon `_parent` chains, `_props` fields including `BoltAction`, `ammoCaliber`, `muzzleModType`).
  - `quests.json` — quest definitions including `CounterCreator` condition structures.
- **Exported DB slice**: `SptDbExporter/export/` (items.json, quests.json, locale_en.json). Not committed. Produced by running `SptDbExporter` against a real SPT install. Used by the Inspector and the integration tests when `SPT_TEMPLATES_DIR` is unset.

## Build

.NET 10 class library. Standard workflow:

```bash
dotnet build -c Release
dotnet test --filter "FullyQualifiedName!~Integration"   # unit tests (fast, hermetic)
dotnet test --filter "Category=Integration"              # integration smoke
```

Integration tests look for the SPT slice in this order: `SPT_TEMPLATES_DIR` + `SPT_LOCALE_EN_PATH` env vars → walk upward from the test binary looking for `SptDbExporter/export/` → short-circuit to a no-op pass. See `AddMissingQuestRequirements.Inspector/SliceLoader.cs` for the resolution logic.

Auto-deploy on Windows: copy `local.props.template` → `local.props`, set `SptRoot`. The `DeployToSptMods` target in each csproj is gated on `$([MSBuild]::IsOSPlatform(Windows))` so it no-ops on Linux / CI.

## Inspector

Two modes, one binary:

- **One-shot CLI** (`inspect.bat [inspector-config.json]`) — run the pipeline once, write `inspector-report.html` + `inspector-report.json`. Self-contained.
- **Serve** (`inspect-serve.bat [--port N] [--no-open]`) — local HTTP server at `http://localhost:5173`, opens the browser, watches `MainConfigPath` for saves. Each `*.jsonc` save reruns the pipeline and pushes the new state over SSE; broken JSONC shows a toast and keeps the last good state. Read-only to disk.

## SPT integration patterns

Every SPT C# mod follows these conventions.

Targets SPT 5.0.x (`SPTushonka.*` 5.0.0 packages, net10.0; assemblies and namespaces are still `SPTarkov.*`). SPT 4.1 stays on the released 3.x builds, SPT 4.0 on 2.x.

**Mod metadata**: one `record ModMetadata : IModMetadata` per project, with `ModGuid`, `Name`, `Author`, `Version`, and `SptVersion` range.

**Entry points**: classes implement `IOnLoad.OnLoadAsync(CancellationToken)` and carry `[Injectable(TypePriority = ...)]`. The DI container (Microsoft.Extensions.DI via `SPTarkov.DI`) resolves and calls them. Constructor params are injected.

**Load order**: this mod runs at `OnLoadOrder.TraderRegistration + 9999`, after trader mods have registered their quests.

**Injected services** used by this mod:
- `TemplateTable` (`SPTarkov.Server.Core.Models.Spt.Tables`) → `.Items` (item DB), `.Quests` (quest DB).
- `ISptLogger<T>` (`SPTarkov.Common.Models.Logging`) → structured logging. Wrapped by `SptModLogger<T>` so the pipeline can stay on the domain-only `IModLogger` surface.
- `LocaleService` (`SPTarkov.Server.Core.Services.Locales`) → item + quest locale lookup (names and descriptions). Item text always comes from the `en` locale first, falling back to the game locale (`Spt/ItemLocale.cs`), because rules and aliases are written against English names; quest text follows the game locale (`gameLocale` in SPT's `locale.json`, default `system`).
- `ModHelper` (`SPTarkov.Server.Core.Helpers.Server`) → `GetAbsolutePathToModFolder(Assembly.GetExecutingAssembly())` for the mod's install path.

JSONC config files are parsed through `Util/JsoncReader.cs` + `Config/ConfigLoader.cs`, which wrap `System.Text.Json` with `JsonCommentHandling.Skip` + `AllowTrailingCommas` and then run the version-migration chain. `ModHelper.GetJsonDataFromFile` is NOT JSONC-safe.

## Architecture

### Three-phase pipeline

Runs once during `IOnLoad.OnLoadAsync()`. See `AddMissingQuestRequirements/Spt/AddMissingQuestRequirementsLoader.cs`.

1. **OverrideReader** (`Pipeline/Override/`) — discovers every mod directory with a `MissingQuestWeapons/` folder, reads `QuestOverrides.jsonc`, `WeaponOverrides.jsonc`, `AttachmentOverrides.jsonc`, and merges them via the `OverrideBehaviour` system. Emits an `OverriddenSettings` container consumed by the other phases.
2. **WeaponCategorizer** / **AttachmentCategorizer** (`Pipeline/Weapon/`, `Pipeline/Attachment/`) — walk the item DB filtered by `weaponLikeAncestors` (weapons) or `Mod` ancestry (attachments), run the rule engine, apply `manualTypeOverrides`, and build the short-name alias map. Default rules for weapons come from `DefaultWeaponRuleFactory.Build(itemDb, config.WeaponLikeAncestors)` — per ancestor `A`, a `{directChildOf:A}` rule when `A` has a subtree (Weapon → AssaultRifle, Knife → OneHandedShortMelee, ThrowWeap → VolumetricThrowWeapon), plus a literal `A` rule so the whole category stays one type (Knife, ThrowWeap, Launcher). The firearm root `Weapon` gets no literal rule: a `Weapon` type would cover every firearm and expand any mixed-category condition to all of them.
3. **QuestPatcher** (`Pipeline/Quest/`) — iterates every `CounterCreator` condition. For each sub-condition it dispatches to every registered `IConditionExpander` (`WeaponArrayExpander`, `WeaponModsExpander`). Expanders mutate in place and don't coordinate.

Adding a new expandable condition field is one new `IConditionExpander` + a registration in `QuestPatcher`'s constructor list in `AddMissingQuestRequirementsLoader.OnLoadAsync`. The patcher core loop stays unchanged.

### CounterCreator sub-condition fields

Each CounterCreator condition holds a `counter.conditions[]` array. Each sub-condition can carry:

| Field | Type | Semantics | Handler |
|-------|------|-----------|---------|
| `weapon` | `string[]` | Flat list of weapon item IDs that count the kill. Honours the caliber filter below. | `WeaponArrayExpander` |
| `weaponCaliber` | `string[]` | Caliber strings (e.g. `"Caliber556x45NATO"`). **Filter**, not expand target — constrains expansion. | `WeaponArrayExpander` (filter) |
| `weaponModsInclusive` | `string[][]` | Each inner array is an AND-bundle; bundles compose with OR. Kill counts iff at least one bundle is fully present on the weapon. | `WeaponModsExpander` |
| `weaponModsExclusive` | `string[][]` | Same structure, inverted: weapon is rejected iff at least one bundle is fully present. | `WeaponModsExpander` |

Fields do not always appear together. Base-game quests usually have `weaponCaliber` / `weaponMods*` alongside a `weapon` array, but mod-added quests can ship `weaponModsInclusive` / `weaponModsExclusive` without any `weapon` array. Each field is processed independently.

### Logging abstraction

Domain phases depend on `IModLogger` (Util/IModLogger.cs), not `ISptLogger<T>`, so they can run offline under the Inspector.

```csharp
public interface IModLogger
{
    void Info(string message);
    void Success(string message);
    void Warning(string message);
    void Debug(string message);   // gated externally
}
```

Implementations:
- `NullModLogger` — no-op singleton, for tests.
- `CapturingModLogger` — per-level lists, for log-assertion tests.
- `FileModLogger` — truncates + appends to `AddMissingQuestRequirements.log` next to the DLL.
- `SptModLogger<T>` — adapter over `ISptLogger<T>`; used inside the server process.
- `DebugFilteringModLogger` — decorator that suppresses `Debug` when `config.Debug == false`.
- `TeeModLogger` — fan-out. `Info` / `Success` / `Warning` write to both sinks; `Debug` writes to the file sink only (the console would flood).

The SPT loader wires: `TeeModLogger(SptModLogger, DebugFilteringModLogger(FileModLogger, config.Debug))`. Call sites call `Debug` unconditionally; the gating happens at the decorator.

### Override system

`OverrideBehaviour` enum: `IGNORE` (default), `MERGE`, `REPLACE`, `DELETE`. Applied at three levels — file, entry, individual array value. Array values support `{ "value": "...", "behaviour": "DELETE" }`. `IGNORE` everywhere means "don't overwrite what an earlier file set, still add what's new": for plain string lists that is a union; for `customTypeRules` a rule is skipped only when an earlier file has the same `Type`. Never make `IGNORE` drop a whole list because the accumulator is non-empty. Folder order is fixed by `ModDirectoryProvider` (shared by the SPT loader and the Inspector): own folder first, then the rest sorted `OrdinalIgnoreCase`. See `Pipeline/Override/OverrideReader.cs` for the merge loop.

Quest override entries merge per condition, not per entry. `MergeHelper.MergeQuestEntries` matches and drops nothing: it keeps every entry whole and stamps it with its effective behaviour and its file's load-order `Layer`. `QuestOverrideResolver` folds them for one condition at a time. An entry targets a condition when its `conditions` names the sub-condition id or the CounterCreator parent id; an empty `conditions` list is quest-wide and targets every condition. For each file in order, the resolver takes that file's entries targeting the condition specifically, or, if it has none, its quest-wide entries, and applies each one: `IGNORE` keeps an earlier result, `REPLACE` takes the entry, `MERGE` field-merges it (lists unioned, more restrictive expansion mode wins), `DELETE` clears the result. Consequences: within one file, a condition-specific entry beats the quest-wide one; across files, a quest-wide entry counts as covering every condition, so a later `IGNORE` entry can't override it. Rationale: `docs/decisions/2026-11-25-per-condition-quest-override-merge.md`.

### Rule-chain type detection

Every item is classified by one of two parallel rule sets:

- **Default rules** live in code. Weapons: `DefaultWeaponRuleFactory` (generated from `WeaponLikeAncestors`). Attachments: `Pipeline/Attachment/DefaultAttachmentRules.cs`.
- **User rules** ship per-mod in `WeaponOverrides.jsonc` / `AttachmentOverrides.jsonc` under `customTypeRules`. `OverrideReader` merges them into `settings.TypeRules` / `settings.AttachmentTypeRules`. User rules are evaluated before defaults.

Each rule is `{ conditions: {...}, type: "TypeName", alsoAs: ["..."] }`. All keys inside `conditions` are ANDed. The engine (`Pipeline/Rules/RuleEngine.cs`) evaluates every rule against every item and unions the matches — an item can belong to many types. `TypeSelector` picks the smallest covering type at expansion time.

Condition keys (registered in `Pipeline/Rules/RuleConditions/ConditionFactory.cs`):

| Key | Checks |
|-----|--------|
| `hasAncestor` | item has a Node with this `_name` anywhere in its `_parent` chain |
| `properties` | every key/value in the object matches `_props.<key> == <value>` |
| `caliber` | `_props.ammoCaliber` equals value |
| `nameContains` | locale name substring (case-insensitive) |
| `nameMatches` | locale name regex (case-insensitive) |
| `descriptionMatches` | locale description regex |
| `pathMatches` | full ancestor path string matches regex (powerful, brittle) |
| `and` / `or` / `not` | meta-conditions composing leaf conditions |

User-authored regex is wrapped in `RegexGuard` (`Pipeline/Rules/RuleConditions/RegexGuard.cs`) with a 500ms `MatchTimeout` and a catching `IsMatchSafe` — pathological patterns degrade to a non-match instead of hanging startup.

The catch-all template `{directChildOf:X}` resolves at runtime to the `_name` of whichever node sits directly below `X` in the item's chain — auto-covers new SPT weapon categories without a config change. An item whose parent is `X` gets no type from that rule: resolving to the item's own name would make a one-member type, and those block the same-type singleton gate in mod-group expansion.

`DefaultAttachmentRules` ships two rule classes:

1. **Structural** — `{directChildOf:X}` for every ancestor under `Mod` (Muzzle → Silencer/FlashHider/MuzzleCombo, Sights → Collimator/OpticScope/…). Covers the whole attachment tree without per-node config.
2. **Functional muzzle types** — `muzzleModType` property rules producing `Suppressor`, `MuzzleBrake`, `Compensator`, `MuzzleAdapter`. BSG's structural parents conflate function (the FlashHider node also holds brakes and compensators); these rules give `TypeSelector` a tighter option when it matters.

Custom categories are first-class: a type named `"AKM"` produced by a user rule is the same shape as `"AssaultRifle"` produced by a default rule — same maps, same expansion.

**`applyToManualOverrides` flag:** non-core rule matches (`nameContains` / `nameMatches` / `pathMatches` / `descriptionMatches`) are suppressed for items already listed in `manualTypeOverrides`, because the override was likely written to escape the heuristic. Set `"applyToManualOverrides": true` on a rule to opt that single rule into stacking on overridden items anyway — use this for grouping rules (e.g. an "HK family" name-match) that should always apply even when the same items carry structural-type overrides.

### Mod-group expansion

`WeaponModsExpander` rewrites each of `weaponModsInclusive` and `weaponModsExclusive`. Each field is processed independently — overrides scoped to one field cannot leak into the other.

**Per-mode processing of original groups (both fields):**

- **`Auto` (default)**:
  - Partition groups into singletons (`Count == 1`) and multi-item bundles (`Count >= 2`).
  - Multi-item bundles pass through verbatim — they're authored AND-bundles and must not be broadened.
  - Singletons expand only if all gates pass:
    1. There are at least 2 singletons in the field (lone singleton → verbatim, mirrors `WeaponArrayExpander.Count >= 2`).
    2. Every singleton's minimal covering type is identical (strict match; catch-all ancestors like `Muzzle` don't count as a shared type).
    3. That type is not in `DefaultAttachmentRules.NoAutoExpandTypes` (`Stock`, `Handguard`, `Mount`, `Magazine`, `Barrel`, `PistolGrip`, `Receiver`). These hold 100+ items each, and two listed stocks don't mean "any stock". Overrides can still name them, and narrower custom types inside them still expand.
  - When all gates pass, emit one singleton group per member of the shared type, plus `canBeUsedAs` aliases per emitted ID.
  - When any gate fails, emit singletons verbatim.
- **`NoExpansion`**: every original group verbatim. Override appends still apply (see below).
- **`WhitelistOnly`**: original field discarded; rebuilt from override-side append-only sources (`includedMods` + `includedModBundles` for the inclusive field; `excludedMods` + `excludedModBundles` for the exclusive field).

**Per-field overrides (since 2.1.0):**

- `includedMods` + `includedModBundles` append only to `weaponModsInclusive`. Required-mods semantics.
- `excludedMods` + `excludedModBundles` append only to `weaponModsExclusive`. Forbidden-mods semantics.
- Drop-on-either-field semantics is gone — nothing in an override entry removes groups from either field. (Pre-2.1.0 `excludedMods` was a drop-filter; see `Migrations.v2_to_v3_Quest` for the schema-version notice surfaced to authors at load time.)
- `includedMods` / `excludedMods` are flat lists of bare ids or type names. Type-name entries expand to one singleton per type member.

**Cartesian bundles (`includedModBundles` / `excludedModBundles`):**

Each outer entry is a list of *sets*: a type-name expands to its member set, a bare id is a singleton-set. The output is the cartesian product, emitted as one AND-bundle per combination.

Example: `[["m60_barrels", "aimpoint_scopes"]]` with 2 barrels and 5 scopes emits 10 bundles of shape `[barrel, scope]`.

Each entry's product is capped by `ModConfig.ModBundleCartesianCap` (default 500). Over-cap entries are truncated and the patcher logs a warning naming the quest/condition/bundle index.

**Output dedupe:** all emitted groups go through a final dedupe by sorted-set key, first-occurrence order. Empty groups are dropped.

**Rationale for strict-per-singleton match:** BSG sometimes lists mixed-category items in a single condition (e.g. 22 silencers + 1 muzzle brake in "The Tarkov Shooter - Part 7"). Union-based type selection would fall through to a broad ancestor and balloon the output. Strict match preserves authored intent when types disagree.

### Config file layout

```
config/
  config.jsonc                          ← global ModConfig
  MissingQuestWeapons/
    QuestOverrides.jsonc                ← excludedQuests + per-quest/per-condition entries
    WeaponOverrides.jsonc               ← manualTypeOverrides, canBeUsedAs, customTypeRules,
                                          aliasNameStripWords, aliasNameExcludeWeapons
    AttachmentOverrides.jsonc           ← manualTypeOverrides, canBeUsedAs, customTypeRules,
                                          aliasNameStripWords
```

`ModConfig` fields (see `Models/ModConfig.cs`): `enabled`, `parentTypes`, `excludedItems`, `excludedWeaponTypes`, `weaponLikeAncestors`, `modBundleCartesianCap`, `includeParentCategories`, `bestCandidateExpansion`, `unknownWeaponHandling`, `validateOverrideIds`, `debug`. Every field has a sane default — the shipped `config.jsonc` is a worked example, not a requirement.

Built-in rules live in code. User rules ride on the `customTypeRules` field of each `*Overrides.jsonc` — no `rules/` subdirectory.

All config files carry a top-level `"version"` integer. Missing version = v0 (TS format) and triggers the full migration chain. Migration functions live in `Config/Migrations.cs` (e.g. `v0_to_v1`, `v3_to_v4_Config`). Newer versions on disk than the binary supports trigger a warning and the file is used as-is.

### Improvements over the TS version

These were the reasons for the rewrite and are all shipped today.

1. **Attachment condition expansion** — `weaponModsInclusive` / `weaponModsExclusive` handled by `WeaponModsExpander` (see §Mod-group expansion). Mod-added quests with no `weapon` array are supported.
2. **Caliber-based type detection** — native `caliber` condition in rules, not limited to custom categories.
3. **Granular condition filtering** — override entries can match conditions by structural properties, not only by condition ID.
4. **Separated logging** — categorization output, patching output, and end-of-run summary are distinct. Full per-condition before/after diff available via the Inspector HTML report.
5. **Rule-chain type detection** — replaces the TS hardcoded bolt-action / pump-action / revolver branches. New detections are a config change, not a code change.
6. **Best-candidate expansion** — opt-in (`bestCandidateExpansion`). When one type covers all but one weapon in a condition, expand using that type and log the outlier instead of silently doing nothing.
7. **Override ID validation** — opt-in (`validateOverrideIds`). Warn at startup when `includedWeapons` / `excludedWeapons` reference IDs not in the DB.
8. **Per-field mod overrides + cartesian bundles** — `includedMods` / `excludedMods` only touch their respective `weaponModsInclusive` / `weaponModsExclusive` fields. New `includedModBundles` / `excludedModBundles` produce AND-bundles via cartesian product of type-sets, capped by `modBundleCartesianCap`. Replaces the v2-era symmetric drop semantic; see `Migrations.v2_to_v3_Quest` for the schema-version notice.

### Key behavioural rules (inherited from TS; do not change without a plan)

- **Weapon field:** single-weapon conditions (`Count == 1`) are never expanded by type. Whitelist (`includedWeapons`) and `canBeUsedAs` still apply. Mirrored by `WeaponArrayExpander.Count >= 2`.
- **Weapon processing order** within a condition: type expansion → whitelist additions → `canBeUsedAs` aliases → blacklist (`excludedWeapons`) removals. Blacklist always runs last.
- **Global exclusions:** `ModConfig.excludedItems` and `excludedWeaponTypes` (any weapon that has a listed type) are add-only filters on the `weapon` field. `WeaponArrayExpander` never adds those weapons, whether by type, `includedWeapons` or alias, and treats ones the condition already lists like any other weapon. They stay in the type maps: removing them there would change type selection and turn type names in overrides into literal IDs. A condition the exclusions would empty is left unchanged with a warning.
- **`NoExpansion` mode:** Under `NoExpansion`, type expansion is suppressed but the full processing order still applies — `includedWeapons` are appended, `excludedWeapons` are applied after additions, and `canBeUsedAs` aliases still resolve. This mirrors the mod side: `NoExpansion` on `weaponModsInclusive` / `weaponModsExclusive` preserves original groups but still appends `includedMods`.
- **Mod fields:** see §Mod-group expansion. Multi-item groups are AND-bundles and are preserved verbatim; singleton expansion fires only with ≥2 singletons sharing the same minimal type, and never for the broad types in `NoAutoExpandTypes`.
- **Unknown IDs** follow `ModConfig.UnknownWeaponHandling`: `Strip` removes with a warning; `KeepInDb` keeps IDs present in the item DB silently and strips others with a warning; `KeepAll` keeps everything silently.
- **`canBeUsedAs` alias expansion:** after the alias map is built, a second pass cross-links all transitive group members.
- **`includeParentCategories: true` (default):** a weapon appears in both its restrictive type and every `parentTypes` ancestor (e.g. a bolt-action sniper is tagged `BoltActionSniperRifle` and `SniperRifle`). Manual-override types walk the parent chain too.

## Releasing

Every PR that ships user-visible behaviour (bugfix, feature, breaking change) must bump `ModMetadata.Version` in `AddMissingQuestRequirements/Spt/ModMetadata.cs` as part of the same PR. Use semver: patch for fixes, minor for additive features, major for breaking changes. Pure-docs / pure-test / pure-refactor PRs may skip the bump. When in doubt, bump.

**`CHANGELOG.md` is user-facing.** Each entry is one or two short sentences: what changed for the user, plus any action they must take (e.g. "set `overrideBehaviour` to `MERGE`"). No root cause or "Before, X happened because Y" narrative, no internal mechanics, and no names of other mods, mod folders or mod-added quests (vanilla quest and weapon names are fine). Reasoning and evidence go in the commit message and PR description.

## C# code style

- **Always use braces** — `if`, `else`, `for`, `foreach`, `while`, `using`, all block statements. No braceless one-liners.
- **No expression-bodied members** for anything with logic. Trivial getters and single-call forwarders are fine.
- **Prefer `var`** when the type is obvious from the right-hand side.
- **`sealed` by default** for concrete classes unless inheritance is intentional.
- **`init`-only properties** for immutable data models (records and config classes).
- **Collection expressions** (`[..x]`, `[]`) over `new List<T>()` where supported.
- **No TODO comments in tracked files.** If it's real work, open an issue; if it's speculation, delete it.
