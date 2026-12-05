using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace CookUi;

/// <summary>
/// Window listing everything that may go in one recipe slot, opened by clicking the slot. Opens
/// beside the recipe panel; the player can drag it, scroll it and close it (Esc or its X).
/// </summary>
internal sealed class VariantsDialog : GuiDialog
{
    private const double GapPx = 6;
    private const double MaxListHeight = 420;
    private const double ScrollbarWidth = 20;
    private const double ScrollbarGap = 6;

    private ElementBounds? listBounds;

    public VariantsDialog(ICoreClientAPI capi) : base(capi) { }

    public override string? ToggleKeyCombinationCode => null;

    /// <summary>Shows <paramref name="variants"/>, beside <paramref name="anchor"/> (the recipe panel).</summary>
    public void Show(SlotVariants variants, ElementBounds anchor)
    {
        double listWidth = GuiElementVariantList.WidthFor(variants);
        double total = GuiElementVariantList.HeightFor(variants);
        double visible = Math.Min(total, MaxListHeight);
        bool scroll = total > visible;

        var bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        var clipBounds = ElementBounds.Fixed(0, 30, listWidth, visible);
        listBounds = ElementBounds.Fixed(0, 0, listWidth, total);
        var scrollBounds = ElementBounds.Fixed(listWidth + ScrollbarGap, 30, ScrollbarWidth, visible);
        bgBounds.WithChildren(clipBounds, scrollBounds);

        // Right of the panel, or left of it when there's no room.
        double width = listWidth + (scroll ? ScrollbarGap + ScrollbarWidth : 0) + 2 * GuiStyle.ElementToDialogPadding;
        double x = anchor.absX + anchor.OuterWidth + GapPx;
        if (x + GuiElement.scaled(width) > capi.Render.FrameWidth) x = anchor.absX - GuiElement.scaled(width) - GapPx;
        var dialogBounds = ElementBounds.Fixed(EnumDialogArea.None,
            Math.Max(0, x) / RuntimeEnv.GUIScale, anchor.absY / RuntimeEnv.GUIScale, width, 100);
        dialogBounds.BothSizing = ElementSizing.FitToChildren;

        SingleComposer?.Dispose();
        var composer = capi.Gui.CreateCompo("cookui-variants", dialogBounds)
            .AddShadedDialogBG(bgBounds, true)
            .AddDialogTitleBar(variants.Title, () => TryClose())
            .BeginChildElements(bgBounds)
                .BeginClip(clipBounds)
                    .AddInteractiveElement(new GuiElementVariantList(capi, listBounds, clipBounds, variants), "list")
                .EndClip();
        if (scroll) composer.AddVerticalScrollbar(OnScroll, scrollBounds, "scrollbar");
        SingleComposer = composer.EndChildElements().Compose();
        if (scroll) SingleComposer.GetScrollbar("scrollbar").SetHeights((float)visible, (float)total);

        if (!IsOpened()) TryOpen();
    }

    private void OnScroll(float value)
    {
        if (listBounds == null) return;
        listBounds.fixedY = -value;
        listBounds.CalcWorldBounds();
    }

    // Only scroll when the mouse is over the window, so the wheel still works elsewhere.
    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (SingleComposer?.Bounds.PointInside(capi.Input.MouseX, capi.Input.MouseY) != true) return;
        base.OnMouseWheel(args);
    }
}
