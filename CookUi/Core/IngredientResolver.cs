using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace CookUi;

/// <summary>
/// Data helpers for recipe sources: expands recipe ingredients (wildcards, variant filters, tags)
/// into the concrete stacks they accept, and works out the satiety they add to a meal.
/// Results are cached and the same list instance is returned for the same ingredient, which is
/// what <see cref="IngredientOption.Accepts"/> wants.
/// </summary>
public class IngredientResolver
{
    /// <summary>Preferred icons, first match wins. Wildcards allowed.</summary>
    private static readonly string[] Representatives =
    {
        "vegetable-carrot",
        "fruit-redapple",
        "poultry-raw",
        "redmeat-raw",
        "fish-raw", "fishraw-*", "fish*",
        "egg-chicken-raw",
        "grain-spelt",
        "mushroom-fieldmushroom-normal",
        "pickledvegetable-carrot",
        "dough-spelt",
    };

    private readonly IWorldAccessor world;
    // Keyed by ingredient object (CookingRecipeIngredient or CraftingRecipeIngredient).
    private readonly Dictionary<object, List<ItemStack>> stacksCache = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<ItemStack>> wildcardCache = new();
    private readonly Dictionary<CookingRecipeIngredient, (float min, float max)?> satietyCache = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<CookingRecipeIngredient, List<ItemStack>> harmlessCache = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CookingRecipeIngredient, List<float?>> satietyEachCache = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CookingRecipeIngredient, List<ItemStack>?> cookedCache = new(ReferenceEqualityComparer.Instance);

    public IngredientResolver(IWorldAccessor world) => this.world = world;

    /// <summary>All concrete stacks the group accepts, wildcards expanded.</summary>
    public List<ItemStack> Stacks(CookingRecipeIngredient ing)
    {
        if (stacksCache.TryGetValue(ing, out var list)) return list;
        list = new List<ItemStack>();
        var seen = new HashSet<AssetLocation>();

        foreach (var vs in ing.ValidStacks)
        {
            if (vs.Code == null) continue;
            if (vs.Code.Path.Contains('*'))
            {
                // Vanilla matches wildcards by code only, ignoring the declared type: soup lists
                // "mushroom-*" as an item, but mushrooms are blocks.
                // World-only variants (picked mushroom stumps, side mushrooms facing other ways,
                // legacy snow-covered ones...) are kept out of the creative inventory: leave them
                // out whenever the wildcard also matches something that is in it.
                var matches = world.Collectibles.Where(c => c?.Code != null && c.WildCardMatch(vs.Code)).ToList();
                if (matches.Any(InCreative)) matches = matches.Where(InCreative).ToList();
                foreach (var c in matches)
                {
                    if (seen.Add(c.Code)) list.Add(new ItemStack(c));
                }
            }
            else if (vs.ResolvedItemstack is { } rs && seen.Add(rs.Collectible.Code))
            {
                var s = rs.Clone();
                s.StackSize = 1;
                list.Add(s);
            }
        }

        stacksCache[ing] = list;
        return list;
    }

    /// <summary>Whether the collectible shows in the creative inventory, by itself or in a stack (liquids in a bucket).</summary>
    private static bool InCreative(CollectibleObject c) =>
        c.CreativeInventoryTabs is { Length: > 0 } || c.CreativeInventoryStacks is { Length: > 0 };

    /// <summary>All concrete stacks a generic recipe ingredient accepts, wildcards expanded (variant filters respected).</summary>
    public List<ItemStack> Stacks(CraftingRecipeIngredient ing)
    {
        if (stacksCache.TryGetValue(ing, out var list)) return list;

        // Mod recipes repeat the same wildcard across hundreds of recipe objects (ACA's 1000+
        // kneading recipes); share the expensive scan between equal ingredients.
        // (Tag conditions are left out: those ingredients just get their own scan.)
        string? valueKey = ing.MatchingType == EnumRecipeMatchType.Exact || !ing.Tags.IsEmpty ? null : string.Join("|",
            ing.Type, ing.MatchingType, ing.Code,
            ing.AllowedVariants == null ? "" : string.Join(",", ing.AllowedVariants),
            ing.SkipVariants == null ? "" : string.Join(",", ing.SkipVariants));
        if (valueKey != null && wildcardCache.TryGetValue(valueKey, out list))
        {
            stacksCache[ing] = list;
            return list;
        }
        list = new List<ItemStack>();

        if (ing.MatchingType != EnumRecipeMatchType.Exact)
        {
            // Wildcards, regexes, tags...: let the ingredient judge every collectible.
            var seen = new HashSet<AssetLocation>();
            foreach (var c in world.Collectibles)
            {
                if (c?.Code == null) continue;
                var stack = new ItemStack(c);
                bool ok;
                try { ok = ing.SatisfiesAsIngredient(stack, false); }
                catch (Exception) { ok = false; }
                if (ok && seen.Add(c.Code)) list.Add(stack);
            }
        }
        else if (ing.ResolvedItemStack is { } rs)
        {
            var s = rs.Clone();
            s.StackSize = 1;
            list.Add(s);
        }

        stacksCache[ing] = list;
        if (valueKey != null) wildcardCache[valueKey] = list;
        return list;
    }

    /// <summary>
    /// The stacks worth suggesting for the group: <see cref="Stacks(CookingRecipeIngredient)"/>
    /// without those that cost health in a meal (poisoned water...), unless all of them do.
    /// </summary>
    public List<ItemStack> Harmless(CookingRecipeIngredient ing, EntityAgent? entity)
    {
        if (harmlessCache.TryGetValue(ing, out var list)) return list;
        var all = Stacks(ing);
        list = all.Where(s => !(NutritionOf(world, s, ing, entity)?.Health < 0)).ToList();
        if (list.Count == 0 || list.Count == all.Count) list = all;
        harmlessCache[ing] = list;
        return list;
    }

    /// <summary>What <paramref name="stack"/> becomes in the finished meal, or null if it stays as it is.</summary>
    public static ItemStack? CookedAs(CookingRecipeIngredient ing, ItemStack stack) =>
        ing.GetMatchingStack(stack)?.CookedStack?.ResolvedItemstack;

    /// <summary><see cref="CookedAs"/> for each of <see cref="Harmless"/>, or null if none changes.</summary>
    public List<ItemStack>? HarmlessCookedAs(CookingRecipeIngredient ing, EntityAgent? entity)
    {
        if (cookedCache.TryGetValue(ing, out var list)) return list;
        var raw = Harmless(ing, entity);
        list = raw.Select(s => CookedAs(ing, s) ?? s).ToList();
        if (list.SequenceEqual(raw, ReferenceEqualityComparer.Instance)) list = null;
        cookedCache[ing] = list;
        return list;
    }

    /// <summary>Satiety each of <see cref="Harmless"/> adds to one serving (fresh), null where none.</summary>
    public List<float?> HarmlessSatietyEach(CookingRecipeIngredient ing, EntityAgent? entity)
    {
        if (satietyEachCache.TryGetValue(ing, out var list)) return list;
        list = Harmless(ing, entity)
            .Select(s => NutritionOf(world, s, ing, entity)?.Satiety is { } v && v != 0 ? v : (float?)null)
            .ToList();
        satietyEachCache[ing] = list;
        return list;
    }

    /// <summary>
    /// Lowest and highest per-serving satiety any accepted item would add to the meal
    /// (fresh, before spoilage), or null if none of them adds any.
    /// </summary>
    public (float min, float max)? SatietyRange(CookingRecipeIngredient ing, EntityAgent? entity)
    {
        if (satietyCache.TryGetValue(ing, out var range)) return range;
        var values = Stacks(ing)
            .Select(s => NutritionOf(world, s, ing, entity)?.Satiety)
            .Where(v => v != null).Select(v => v!.Value).ToList();
        range = values.All(v => v == 0) ? null : (values.Min(), values.Max());
        satietyCache[ing] = range;
        return range;
    }

    /// <summary>
    /// What one serving's worth of <paramref name="stack"/> adds to a meal. Mirrors
    /// BlockMeal.GetContentNutritionProperties (without spoilage) so numbers match the game's tooltip.
    /// </summary>
    public static FoodNutritionProperties? NutritionOf(IWorldAccessor world, ItemStack stack, CookingRecipeIngredient? ing, EntityAgent? entity)
    {
        try
        {
            var nutri = stack.Clone();
            nutri.StackSize = (int)(BlockLiquidContainerBase.GetContainableProps(nutri)?.ItemsPerLitre ?? 1f);
            float mul = 1f;
            if (ing != null)
            {
                mul = ing.GetMatchingStack(nutri)?.StackSize ?? 1;
                nutri.StackSize = (int)(nutri.StackSize * ing.PortionSizeLitres);
            }
            var props = BlockMeal.GetIngredientStackNutritionProperties(world, nutri, entity)?.Clone();
            if (props == null) return null;
            props.Satiety *= mul;
            props.Health *= mul;
            return props;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Satiety multiplier from how spoiled <paramref name="stack"/> is (1 when fresh).</summary>
    public static float SpoilageMul(IWorldAccessor world, ItemStack stack, EntityAgent? entity) =>
        SpoilageMul(world, stack, entity, GlobalConstants.FoodSpoilageSatLossMul);

    /// <summary>Health multiplier from how spoiled <paramref name="stack"/> is (1 when fresh).</summary>
    public static float HealthSpoilageMul(IWorldAccessor world, ItemStack stack, EntityAgent? entity) =>
        SpoilageMul(world, stack, entity, GlobalConstants.FoodSpoilageHealthLossMul);

    private static float SpoilageMul(IWorldAccessor world, ItemStack stack, EntityAgent? entity,
        System.Func<float, ItemStack, EntityAgent?, float> lossMul)
    {
        try
        {
            var copy = stack.Clone();
            float level = copy.Collectible.UpdateAndGetTransitionState(world, new DummySlot(copy), EnumTransitionType.Perish)?.TransitionLevel ?? 0f;
            return lossMul(level, copy, entity);
        }
        catch (Exception)
        {
            return 1f;
        }
    }

    /// <summary>A typical item of the group for icons: a carrot for vegetables, an apple for fruit...</summary>
    public static ItemStack? Representative(List<ItemStack> stacks)
    {
        if (stacks.Count == 0) return null;
        if (stacks.Count == 1) return stacks[0];
        foreach (var pattern in Representatives)
        {
            var hit = stacks.FirstOrDefault(s => WildcardUtil.Match(new AssetLocation(pattern), s.Collectible.Code));
            if (hit != null) return hit;
        }
        return stacks[0];
    }

    public static string SafeName(ItemStack stack)
    {
        try { return stack.GetName()?.Trim() ?? ""; }
        catch (Exception) { return ""; }
    }

    public static string Capitalize(string s) =>
        s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];
}
