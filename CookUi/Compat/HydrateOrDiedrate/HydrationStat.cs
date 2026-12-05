using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CookUi.Compat.HydrateOrDiedrate;

/// <summary>
/// Hydration from Hydrate or Diedrate (https://mods.vintagestory.at/hydrateordiedrate). The server
/// writes it to each item's "hydration" attribute, which is synced to clients; with thirst turned
/// off in its config there is none, so nothing shows. A meal's hydration per serving is the plain
/// sum of its contents' values (HydrationCalculator.GetTotalHydration), whatever their portion size.
/// </summary>
public sealed class HydrationStat : IFoodStat
{
    public const string ModId = "hydrateordiedrate";

    public string Id => "hydrateordiedrate:hydration";
    public string Name => Lang.Get("cookui:hod-hydration");

    public float Amount(ItemStack stack) => stack.Collectible?.Attributes?["hydration"].AsFloat() ?? 0f;
}
