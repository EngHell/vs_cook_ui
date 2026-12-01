using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CookUi;

// Public extension API for the oven panel: the read-only panel shown while the player looks at an
// oven (a block that bakes without a dialog). A client mod adds its oven like this:
//
//   var cookUi = capi.ModLoader.GetModSystem<CookUi.CookUiModSystem>();
//   cookUi?.RegisterOven(new MyOvenStation());
//
// As with recipe sources, the oven only describes its state as data (temperatures, what's in each
// slot, what it turns into and how far along it is). How that looks is decided by Cook UI alone.

/// <summary>A block that bakes, shown in Cook UI's oven panel while the player looks at it.</summary>
public interface IOvenStation
{
    /// <summary>Unique id, e.g. "clayoven" or "mymod:oven".</summary>
    string Id { get; }

    /// <summary>
    /// If <paramref name="blockEntity"/> is this oven, fills <paramref name="state"/> and returns
    /// true; otherwise returns false without touching it. Called every tick (100 ms) for the block
    /// the player looks at, so check the type first and keep it cheap. <paramref name="state"/>
    /// arrives reset (header cleared, slots emptied), so only set what this oven knows.
    /// </summary>
    bool Read(BlockEntity blockEntity, OvenState state);
}

/// <summary>What an oven panel shows: a header and one row per oven slot.</summary>
public sealed class OvenState
{
    private OvenSlot[] slots = Array.Empty<OvenSlot>();

    /// <summary>Panel title, usually the block's placed name.</summary>
    public string Title = "";
    /// <summary>Oven temperature in °C. At 25 or below it reads as "Cold".</summary>
    public float Temperature;
    /// <summary>The oven is heating right now (fire lit, power on...); highlights the temperature.</summary>
    public bool Heating;
    /// <summary>Fill (0 to 1) of a flame next to the temperature: fuel or power left. Null for no flame.</summary>
    public float? HeatLevel;
    /// <summary>A short second header line: advice or status. Null for none.</summary>
    public string? Hint;
    /// <summary>The hint is a warning (something stops the baking).</summary>
    public bool HintWarns;

    /// <summary>One entry per oven slot, in slot order. Size it with <see cref="SetSlotCount"/>.</summary>
    public IReadOnlyList<OvenSlot> Slots => slots;

    /// <summary>
    /// Sizes <see cref="Slots"/>. Keeps the existing entries when the count doesn't change, so
    /// what <see cref="OvenSlot.SetBaking"/> caches survives from one tick to the next.
    /// </summary>
    public void SetSlotCount(int count)
    {
        count = Math.Max(1, count);
        if (slots.Length == count) return;
        slots = new OvenSlot[count];
        for (int i = 0; i < count; i++) slots[i] = new OvenSlot();
    }

    /// <summary>Called by Cook UI before each <see cref="IOvenStation.Read"/>.</summary>
    internal void Reset()
    {
        Title = "";
        Temperature = 0;
        Heating = false;
        HeatLevel = null;
        Hint = null;
        HintWarns = false;
        foreach (var slot in slots) slot.Reset();
    }
}

/// <summary>
/// One oven slot. Usually filled with <see cref="SetBaking"/> (vanilla-style baking) or
/// <see cref="SetFuel"/>; the fields can also be set directly for ovens that bake differently.
/// </summary>
public sealed class OvenSlot
{
    /// <summary>Items bake once they reach at least this (BlockEntityOven.HeatInput), whatever their browning point.</summary>
    public const float MinBakeTemperature = 100;

    /// <summary>What's in the slot, or null when empty.</summary>
    public ItemStack? Stack;
    /// <summary>What it turns into once the current stage ends; null if it doesn't change any more.</summary>
    public ItemStack? Result;
    /// <summary>The next stage is a burnt one (charred bread...): the row warns instead.</summary>
    public bool Burns;
    /// <summary>Finished, and nothing more will happen to it (the oven stopped for good).</summary>
    public bool Done;
    /// <summary>Progress through the current stage, 0 to 1.</summary>
    public float Progress;
    /// <summary>The item's own temperature in °C.</summary>
    public float Temperature;
    /// <summary>Temperature the item must pass before it bakes at all.</summary>
    public float BakeTemperature = MinBakeTemperature;

    /// <summary>The slot holds fuel instead of something to bake (the clay oven's firewood).</summary>
    public bool IsFuel;
    /// <summary>Fuel left, 0 to 1; 0 while unlit.</summary>
    public float FuelLeft;
    /// <summary>Seconds of burning left.</summary>
    public float FuelSeconds;

    // What SetBaking last described, so the result is only recomputed when the contents change.
    private ItemStack? describedFor;
    private ItemStack? describedResult;
    private bool describedBurns;
    private float levelFrom, levelTo = 1;

    /// <summary>
    /// Fills the slot the way the vanilla clay oven bakes: result and progress from the stack's
    /// <see cref="BakingProperties"/> (or its bake-type smelting), temperatures from
    /// <paramref name="data"/>. Works for any oven that keeps an <see cref="OvenItemData"/> per
    /// slot. A null <paramref name="stack"/> empties the slot.
    /// </summary>
    public void SetBaking(IWorldAccessor world, ItemStack? stack, OvenItemData? data)
    {
        IsFuel = false;
        Stack = stack;
        if (stack == null)
        {
            Result = null;
            Burns = false;
            Progress = 0;
            return;
        }
        if (describedFor == null || !SameStack(world, describedFor, stack))
        {
            Describe(world, stack);
            describedFor = stack.Clone();
        }
        Result = describedResult;
        Burns = describedBurns;

        Temperature = data?.temp ?? 0;
        BakeTemperature = Math.Max(MinBakeTemperature, data is { BrowningPoint: > 0 } ? data.BrowningPoint : 160);
        Progress = data == null || levelTo <= levelFrom ? 0
            : GameMath.Clamp((data.BakedLevel - levelFrom) / (levelTo - levelFrom), 0, 1);
    }

    /// <summary>Marks the slot as holding fuel: <paramref name="left"/> is 0 to 1, 0 while unlit.</summary>
    public void SetFuel(ItemStack stack, float left, float secondsLeft)
    {
        Stack = stack;
        IsFuel = true;
        Result = null;
        Burns = false;
        FuelLeft = GameMath.Clamp(left, 0, 1);
        FuelSeconds = secondsLeft;
    }

    internal void Reset()
    {
        Stack = Result = null;
        Burns = Done = IsFuel = false;
        Progress = Temperature = FuelLeft = FuelSeconds = 0;
        BakeTemperature = MinBakeTemperature;
    }

    private static bool SameStack(IWorldAccessor world, ItemStack a, ItemStack b) =>
        a.StackSize == b.StackSize && a.Equals(world, b, GlobalConstants.IgnoredStackAttributes);

    /// <summary>Works out the stage's result the same way BlockEntityOven.IncrementallyBake does.</summary>
    private void Describe(IWorldAccessor world, ItemStack input)
    {
        var props = BakingProperties.ReadFrom(input);
        levelFrom = props?.LevelFrom ?? 0;
        levelTo = props?.LevelTo ?? 1;
        ItemStack? result = null;

        if (props?.ResultCode is { } code)
        {
            var loc = new AssetLocation(code);
            result = input.Class == EnumItemClass.Block
                ? world.GetBlock(loc) is { } block ? new ItemStack(block) : null
                : world.GetItem(loc) is { } item ? new ItemStack(item) : null;
            if (result != null)
            {
                // Pies carry their filling over this way; without it they'd show as empty crusts.
                try { input.Collectible.GetCollectibleInterface<IBakeableCallback>()?.OnBaked(input.Clone(), result); }
                catch (Exception) { /* cosmetic only */ }
            }
        }
        else
        {
            var comb = input.Collectible.GetCombustibleProperties(world, input, null);
            if (comb?.SmeltingType == EnumSmeltType.Bake && comb.SmeltedStack?.ResolvedItemstack is { } smelted)
            {
                result = smelted.Clone();
            }
        }

        describedResult = result;
        // No generic "burnt" flag exists; vanilla's burnt stages (bread, pies) are all called charred.
        describedBurns = result?.Collectible?.Code?.Path.Contains("charred") == true;
    }
}
