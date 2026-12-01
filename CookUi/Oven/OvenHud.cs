using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CookUi.Oven;

/// <summary>
/// Read-only panel shown while the player looks at an oven: any block a registered
/// <see cref="IOvenStation"/> recognizes (clay oven, electric oven...). Ovens have no dialog and the
/// server only takes items through right-clicks, so this stays client-only: loading and unloading
/// still works the usual way, the panel just shows what's going on.
/// </summary>
internal sealed class OvenHud : HudElement
{
    /// <summary>Distance between the crosshair and the panel's left edge.</summary>
    private const double CrosshairGap = 60;

    private readonly CookUiConfig config;
    private readonly IReadOnlyList<IOvenStation> ovens;
    private readonly OvenState state = new();
    private readonly HashSet<string> failed = new();
    private string composedKey = "";

    public OvenHud(ICoreClientAPI capi, CookUiConfig config, IReadOnlyList<IOvenStation> ovens) : base(capi)
    {
        this.config = config;
        this.ovens = ovens;
    }

    public override bool Focusable => false;
    public override bool ShouldReceiveMouseEvents() => false;
    public override bool ShouldReceiveKeyboardEvents() => false;

    /// <summary>Called periodically by the mod system; shows, refreshes or hides the panel.</summary>
    public void Update()
    {
        var be = config.ShowOvenPanel ? LookedAt() : null;
        if (be == null || !Read(be))
        {
            if (IsOpened()) TryClose();
            return;
        }

        // The static layer holds the title and slot backgrounds.
        string key = Lang.CurrentLocale + "|" + state.Title + "|" + state.Slots.Count;
        if (key != composedKey || SingleComposer == null)
        {
            composedKey = key;
            Compose();
        }
        if (!IsOpened()) TryOpen();
    }

    /// <summary>Asks the ovens, latest registered first, so a mod can take over a type Cook UI already knows.</summary>
    private bool Read(BlockEntity be)
    {
        for (int i = ovens.Count - 1; i >= 0; i--)
        {
            var oven = ovens[i];
            state.Reset();
            try
            {
                if (oven.Read(be, state)) return true;
            }
            catch (Exception e)
            {
                // Once per oven: this runs every tick.
                if (failed.Add(oven.Id))
                {
                    capi.Logger.Error("[cookui] Oven '{0}' ({1}) failed to read {2}: {3}",
                        oven.Id, oven.GetType().FullName, be.GetType().FullName, e);
                }
            }
        }
        return false;
    }

    private BlockEntity? LookedAt()
    {
        var pos = capi.World.Player?.CurrentBlockSelection?.Position;
        return pos == null ? null : capi.World.BlockAccessor.GetBlockEntity(pos);
    }

    private void Compose()
    {
        double width = GuiElementOvenRows.Width;
        double height = GuiElementOvenRows.HeightFor(state.Slots.Count);

        var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        var rowsBounds = ElementBounds.Fixed(0, 0, width, height);
        bgBounds.WithChildren(rowsBounds);

        // Right of the crosshair, vertically centred, so it never covers the oven itself.
        double offsetX = width / 2 + GuiStyle.ElementToDialogPadding + CrosshairGap;
        var dialogBounds = ElementStdBounds.AutosizedMainDialog
            .WithAlignment(EnumDialogArea.CenterMiddle)
            .WithFixedAlignmentOffset(offsetX, 0);

        SingleComposer?.Dispose();
        SingleComposer = capi.Gui.CreateCompo("cookui-oven", dialogBounds)
            .AddShadedDialogBG(bgBounds, false)
            .BeginChildElements(bgBounds)
                .AddInteractiveElement(new GuiElementOvenRows(capi, rowsBounds, state), "oven")
            .EndChildElements()
            .Compose();
    }
}
