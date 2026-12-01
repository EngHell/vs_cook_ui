using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace CookUi.Compat.StoneBakeOven;

/// <summary>
/// Stone Bake Oven's baking space: a copy of the clay oven's baking (same <see cref="OvenItemData"/>
/// per slot, synced to the client) without fuel of its own. It takes its temperature from the
/// neighbouring heat distribution blocks, fed by the heat source's fire (BlockEntityOvenBakingTop.OnBurnTick).
/// Read by reflection, so we don't reference its DLL.
/// </summary>
public sealed class BakingSpaceStation : IOvenStation
{
    public const string StationId = SbOven.ModId + ":bakingspace";
    private const string EntityType = "StoneBakeOven.BlockEntityOvenBakingTop";

    private sealed record Accessors(FieldInfo? Temp, FieldInfo? Data, PropertyInfo? Capacity);

    private readonly Dictionary<Type, Accessors?> accessors = new();

    public string Id => StationId;

    public bool Read(BlockEntity blockEntity, OvenState state)
    {
        if (blockEntity is not BlockEntityContainer { Inventory: { } inv } be || Get(be.GetType()) is not { } acc) return false;
        var world = be.Api.World;

        float temp = acc.Temp?.GetValue(be) is float t ? t : 0;
        var data = acc.Data?.GetValue(be) as OvenItemData[];
        int capacity = acc.Capacity?.GetValue(be) is int c ? c : inv.Count;

        state.Title = be.Block.GetPlacedBlockName(world, be.Pos);
        state.Temperature = temp;
        // No fire of its own: it "heats" while hot enough to bake.
        state.Heating = temp >= OvenSlot.MinBakeTemperature;
        state.SetSlotCount(capacity);

        for (int i = 0; i < state.Slots.Count; i++)
        {
            var stack = i < inv.Count ? inv[i]?.Itemstack : null;
            state.Slots[i].SetBaking(world, stack, data != null && i < data.Length ? data[i] : null);
        }

        if (temp < OvenSlot.MinBakeTemperature) state.Hint = Lang.Get("cookui:stoneoven-cold");
        return true;
    }

    private Accessors? Get(Type type)
    {
        if (accessors.TryGetValue(type, out var acc)) return acc;
        acc = null;
        if (TypeNames.Find(type, EntityType) is { } t)
        {
            acc = new Accessors(
                t.GetField("ovenTemperature", BindingFlags.Instance | BindingFlags.Public),
                t.GetField("bakingData", BindingFlags.Instance | BindingFlags.NonPublic),
                t.GetProperty("bakeableCapacity", BindingFlags.Instance | BindingFlags.Public));
        }
        accessors[type] = acc;
        return acc;
    }
}
