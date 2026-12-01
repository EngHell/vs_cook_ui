using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CookUi.Compat.ElectricalProgressive;

/// <summary>
/// Electrical Progressive: QoL's electric oven. It bakes like the clay oven (same
/// <see cref="OvenItemData"/> per slot, synced to the client), has no fuel, and heats in
/// proportion to the power it gets (BlockEntityEOven.OnBurnTick). Read by reflection, so we
/// don't reference its DLL.
/// </summary>
public sealed class EOvenStation : IOvenStation
{
    public const string StationId = "electricalprogressiveqol:eoven";
    private const string EntityType = "ElectricalProgressive.Content.Block.EOven.BlockEntityEOven";
    private const string BehaviorType = "ElectricalProgressive.Content.Block.EOven.BEBehaviorEOven";
    /// <summary>The mod's AssetsFinalize tags the last good stage and the burnt one "finished" (both sides).</summary>
    private const string FoodTagKey = "foodtag";

    private sealed record Accessors(FieldInfo? Temp, FieldInfo? Data, PropertyInfo? Capacity);

    private readonly Dictionary<Type, Accessors?> accessors = new();
    private readonly Dictionary<Type, PropertyInfo?> powerProps = new();

    public string Id => StationId;

    public bool Read(BlockEntity blockEntity, OvenState state)
    {
        if (blockEntity is not BlockEntityContainer { Inventory: { } inv } be || Get(be.GetType()) is not { } acc) return false;
        var world = be.Api.World;

        int capacity = acc.Capacity?.GetValue(be) is int c ? c : 4;
        float temp = acc.Temp?.GetValue(be) is float t ? t : 0;
        var data = acc.Data?.GetValue(be) as OvenItemData[];
        int power = Power(be);
        string? variant = be.Block?.Variant?["state"];
        bool enabled = variant == "enabled", burntOut = variant == "burned";
        int maxPower = Math.Max(1, be.Block?.Attributes?["maxConsumption"].AsInt(100) ?? 100);

        state.Title = be.Block!.GetPlacedBlockName(world, be.Pos);
        state.Temperature = temp;
        state.Heating = enabled && power > 0;
        state.HeatLevel = state.Heating ? GameMath.Clamp(power / (float)maxPower, 0, 1) : null;
        state.SetSlotCount(capacity);

        bool any = false, allFinished = true;
        for (int i = 0; i < state.Slots.Count; i++)
        {
            if (i >= inv.Count || inv[i]?.Itemstack is not { } stack) continue;
            any = true;
            allFinished &= IsFinished(stack);
        }

        for (int i = 0; i < state.Slots.Count; i++)
        {
            var stack = i < inv.Count ? inv[i]?.Itemstack : null;
            var slot = state.Slots[i];
            slot.SetBaking(world, stack, data != null && i < data.Length ? data[i] : null);
            // While anything is still baking the oven stays on and finished items keep going, so
            // they can still burn; only once everything is finished does it switch off for good.
            slot.Done = stack != null && allFinished;
        }

        if (burntOut)
        {
            state.Hint = Lang.Get("cookui:eoven-burnt");
            state.HintWarns = true;
        }
        else if (any && allFinished) state.Hint = Lang.Get("cookui:eoven-done");
        else if (any && power <= 0)
        {
            state.Hint = Lang.Get("cookui:eoven-no-power");
            state.HintWarns = true;
        }
        else state.Hint = Lang.Get("cookui:eoven-power", power, maxPower);
        return true;
    }

    /// <summary>The oven stops once every item in it is tagged finished (BEBehaviorEOven.Working).</summary>
    private static bool IsFinished(ItemStack stack) =>
        stack.Collectible?.Attributes?[FoodTagKey].AsString() == "finished";

    private int Power(BlockEntity be)
    {
        foreach (var behavior in be.Behaviors)
        {
            var type = behavior.GetType();
            if (type.FullName != BehaviorType) continue;
            if (!powerProps.TryGetValue(type, out var prop))
            {
                powerProps[type] = prop = type.GetProperty("PowerSetting", BindingFlags.Instance | BindingFlags.Public);
            }
            return prop?.GetValue(behavior) is int p ? p : 0;
        }
        return 0;
    }

    private Accessors? Get(Type type)
    {
        if (accessors.TryGetValue(type, out var acc)) return acc;
        acc = null;
        if (TypeNames.Find(type, EntityType) is { } t)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
            acc = new Accessors(t.GetField("OvenTemperature", flags), t.GetField("BakingData", flags),
                t.GetProperty("BakeableCapacity", flags));
        }
        accessors[type] = acc;
        return acc;
    }
}
