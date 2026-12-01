# Cook UI

Client-only Vintage Story mod (`CookUi/`, mod id `cookui`, root namespace `CookUi`).
Public extension API documented in [EXTENDING.md](EXTENDING.md).

## Extension principles

- Every feature that shows something for a block (recipe panel, oven panel...) is open to other
  mods through a public contract in `CookUi/Core/` (`Api.cs`, `OvenApi.cs`) plus a `Register...`
  method on `CookUiModSystem`.
- Contracts are **data only**: implementers describe what's there; Cook UI alone decides layout,
  icons, colours, wording and ordering. Presentation classes stay `internal`.
- Cook UI's own support (vanilla and other mods) is registered through that same public API,
  never wired in directly, so the built-in code doubles as reference implementations.
- When a contract changes, update EXTENDING.md in the same change.

## Compatibility with other mods

- Each supported mod gets its own folder `CookUi/Compat/<ModName>/` and namespace
  `CookUi.Compat.<ModName>` (e.g. `CookUi.Compat.StoneBakeOven`). Nothing mod-specific lives
  outside `Compat/`.
- Don't reference other mods' DLLs. Recognize their types by full name (`Compat/TypeNames.cs`)
  and read their state by reflection, caching the `FieldInfo`/`PropertyInfo` per type and
  tolerating members that disappear.
- Register compat in `CookUiModSystem.StartClientSide` only when
  `api.ModLoader.IsModEnabled(<modid>)`; keep the mod id as a constant in the compat folder.
- If a mod's block cooks or bakes the vanilla way (e.g. an `InventorySmelting` pot station or
  per-slot `OvenItemData`), reuse the existing sources and helpers (`CookingRecipeSource`,
  `OvenSlot.SetBaking`) instead of duplicating the logic.
- New player-facing text goes in both `assets/cookui/lang/en.json` and `es-419.json`.
