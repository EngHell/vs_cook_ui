using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace CookUi.Compat.StoneBakeOven;

/// <summary>
/// Stone Bake Oven's cooking space, its firepit alternative. Its inventory is a vanilla
/// <see cref="InventorySmelting"/> (pot slot 1, cooking slots 3-6) and it cooks through the same
/// DoSmelt path as the firepit, so the firepit's recipe sources apply unchanged. Recognized by
/// type name: we don't reference its DLL.
/// </summary>
public sealed class CookingSpaceStation : ICookingStation
{
    public const string StationId = SbOven.ModId + ":cookingspace";
    private const string DialogType = "StoneBakeOven.GuiDialogBlockEntityCookingTop";

    public string Id => StationId;
    public string Title => Lang.Get("cookui:panel-title");

    public StationContents? GetContents(GuiDialog dialog)
    {
        if (dialog is not GuiDialogBlockEntity { Inventory: InventorySmelting inv } || !inv.HaveCookingContainer) return null;
        if (!TypeNames.IsA(dialog, DialogType)) return null;
        return new StationContents(inv[1].Itemstack, inv.CookingSlots);
    }
}
