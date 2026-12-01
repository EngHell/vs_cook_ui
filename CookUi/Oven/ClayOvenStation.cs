using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace CookUi;

/// <summary>
/// The vanilla clay oven. Everything shown is already synced to the client (oven and item
/// temperatures, bake level, fuel time); private fields are read by reflection and skipped if an
/// update renames them.
/// </summary>
public sealed class ClayOvenStation : IOvenStation
{
    private static readonly FieldInfo? BakingDataField =
        typeof(BlockEntityOven).GetField("bakingData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo? FuelBurnTimeField =
        typeof(BlockEntityOven).GetField("fuelBurnTime", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>BlockEntityOven.TryIgnite: fuelBurnTime = 45 + 5 per firewood.</summary>
    private const float BaseBurnTime = 45, BurnTimePerFuel = 5;
    /// <summary>BlockEntityOven.OnBurnTick runs fuel time down 1.25× faster than real time.</summary>
    private const float BurnTimeSpeed = 1.25f;

    public string Id => CookUiModSystem.ClayOvenId;

    public bool Read(BlockEntity blockEntity, OvenState state)
    {
        if (blockEntity is not BlockEntityOven oven) return false;
        var world = oven.Api.World;

        state.Title = oven.Block.GetPlacedBlockName(world, oven.Pos);
        state.Temperature = oven.ovenTemperature;
        state.Heating = oven.IsBurning;
        state.SetSlotCount(oven.bakeableCapacity);

        var data = BakingDataField?.GetValue(oven) as OvenItemData[];
        float fuelTime = FuelBurnTimeField?.GetValue(oven) is float f ? f : 0;
        bool fuelMode = oven.HasFuel, hasBakeables = false;

        for (int i = 0; i < state.Slots.Count; i++)
        {
            var slot = state.Slots[i];
            var stack = oven.Inventory[i]?.Itemstack;

            // The firewood shares the first slot.
            if (fuelMode && i == 0 && stack != null)
            {
                float max = BaseBurnTime + BurnTimePerFuel * stack.StackSize;
                slot.SetFuel(stack, oven.IsBurning ? fuelTime / max : 0, fuelTime / BurnTimeSpeed);
                if (oven.IsBurning) state.HeatLevel = slot.FuelLeft;
                continue;
            }

            slot.SetBaking(world, stack, data != null && i < data.Length ? data[i] : null);
            hasBakeables |= stack != null;
        }

        // Same advice as the oven's own block info.
        if (!oven.IsBurning && oven.ovenTemperature <= 25) state.Hint = Lang.Get("clayoven-preheat-warning");
        else if (!oven.IsBurning && oven.ovenTemperature < OvenSlot.MinBakeTemperature && hasBakeables)
        {
            state.Hint = Lang.Get("Reheat to continue baking");
        }
        return true;
    }
}
