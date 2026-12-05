using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CookUi;

/// <summary>
/// Scrollable list for <see cref="VariantsDialog"/>: a header naming the value columns, then each
/// group's heading (gold) and its items as "[icon] name ... values". Drawn every frame, like the
/// recipe rows, so it scrolls inside its clip.
/// </summary>
internal sealed class GuiElementVariantList : GuiElement
{
    private const double RowHeight = 30;
    private const double HeadingHeight = 26;
    private const double IconSpace = 32;
    private const double NameWidth = 230;
    private const double ColumnWidth = 74;

    private static readonly double[] White = { 1, 1, 1, 1 };
    private static readonly double[] Gold = { 1.0, 0.8, 0.3, 1.0 };
    private static readonly double[] Grey = { 0.7, 0.7, 0.7, 1.0 };

    private enum LineKind { Header, Heading, Item }
    private sealed record Line(LineKind Kind, double Y, double Height, string Text, string?[] Values, ItemSlot? Slot);

    private readonly ElementBounds clipBounds;
    private readonly int columns;
    private readonly List<Line> lines = new();
    private readonly Dictionary<string, LoadedTexture> textCache = new();
    private LoadedTexture? hoverTex;

    public GuiElementVariantList(ICoreClientAPI capi, ElementBounds bounds, ElementBounds clipBounds, SlotVariants variants)
        : base(capi, bounds)
    {
        this.clipBounds = clipBounds;
        columns = variants.Columns.Count;
        double y = 0;
        if (columns > 0)
        {
            lines.Add(new Line(LineKind.Header, y, HeadingHeight, "", variants.Columns.ToArray<string?>(), null));
            y += HeadingHeight;
        }
        foreach (var group in variants.Groups)
        {
            if (group.Heading != null)
            {
                lines.Add(new Line(LineKind.Heading, y, HeadingHeight, group.Heading, Array.Empty<string?>(), null));
                y += HeadingHeight;
            }
            foreach (var item in group.Items)
            {
                lines.Add(new Line(LineKind.Item, y, RowHeight, item.Name, item.Values, new DummySlot(item.Icon)));
                y += RowHeight;
            }
        }
    }

    public static double WidthFor(SlotVariants v) => IconSpace + NameWidth + v.Columns.Count * ColumnWidth;

    public static double HeightFor(SlotVariants v) =>
        (v.Columns.Count > 0 ? HeadingHeight : 0)
        + v.Groups.Sum(g => (g.Heading != null ? HeadingHeight : 0) + g.Items.Count * RowHeight);

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        Bounds.CalcWorldBounds();
        int w = Math.Max(1, (int)Bounds.InnerWidth), h = Math.Max(1, (int)scaled(RowHeight));
        using var hover = new ImageSurface(Format.Argb32, w, h);
        using (var hctx = genContext(hover))
        {
            hctx.SetSourceRGBA(1.0, 0.8, 0.3, 0.18);
            RoundRectangle(hctx, 0, 0, w, h, 3);
            hctx.Fill();
        }
        hoverTex = new LoadedTexture(api);
        generateTexture(hover, ref hoverTex);
    }

    public override void RenderInteractiveElements(float deltaTime)
    {
        int mx = api.Input.MouseX, my = api.Input.MouseY;
        bool mouseInView = clipBounds.PointInside(mx, my);
        double left = Bounds.renderX;
        double nameX = left + scaled(IconSpace);
        double valuesRight = left + Bounds.InnerWidth - scaled(6);

        foreach (var line in lines)
        {
            double y = Bounds.renderY + scaled(line.Y), h = scaled(line.Height);
            if (y + h < clipBounds.renderY || y > clipBounds.renderY + clipBounds.InnerHeight) continue;

            switch (line.Kind)
            {
                case LineKind.Header:
                    DrawValues(line.Values, Grey, valuesRight, y, h, bold: false);
                    break;
                case LineKind.Heading:
                    DrawText(line.Text, Gold, left + scaled(4), y, h, scaled(IconSpace + NameWidth), bold: true);
                    break;
                default:
                    if (mouseInView && my >= y && my < y + h && mx >= left && mx < left + Bounds.InnerWidth && hoverTex != null)
                        api.Render.Render2DTexturePremultipliedAlpha(hoverTex.TextureId, left, y, hoverTex.Width, h, 50);
                    api.Render.RenderItemstackToGui(line.Slot!, left + scaled(IconSpace) / 2, y + h / 2, 100,
                        (float)scaled(RowHeight * 0.7), -1, true, false, false);
                    DrawText(line.Text, White, nameX, y, h, scaled(NameWidth - 8), bold: false);
                    DrawValues(line.Values, White, valuesRight, y, h, bold: false);
                    break;
            }
        }
    }

    /// <summary>Values right-aligned in their columns, the last column ending at <paramref name="right"/>.</summary>
    private void DrawValues(string?[] values, double[] color, double right, double y, double h, bool bold)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] is not { } v) continue;
            var tex = Text(v, color, bold, scaled(ColumnWidth - 6));
            double colRight = right - (values.Length - 1 - i) * scaled(ColumnWidth);
            Blit(tex, colRight - tex.Width, y + (h - tex.Height) / 2);
        }
    }

    private void DrawText(string text, double[] color, double x, double y, double h, double maxWidth, bool bold)
    {
        var tex = Text(text, color, bold, maxWidth);
        Blit(tex, x, y + (h - tex.Height) / 2);
    }

    private void Blit(LoadedTexture tex, double x, double y) =>
        api.Render.Render2DTexturePremultipliedAlpha(tex.TextureId, x, y, tex.Width, tex.Height, 200);

    /// <summary>A cached text texture, cut short with "…" past <paramref name="maxWidth"/> pixels.</summary>
    private LoadedTexture Text(string text, double[] color, bool bold, double maxWidth)
    {
        string key = text + "|" + string.Join(",", color) + "|" + bold + "|" + (int)maxWidth;
        if (textCache.TryGetValue(key, out var tex)) return tex;
        var font = CairoFont.WhiteSmallText().WithColor(color);
        if (bold) font = font.WithWeight(FontWeight.Bold);
        string shown = text;
        if (font.GetTextExtents(shown).XAdvance > maxWidth)
        {
            while (shown.Length > 1 && font.GetTextExtents(shown + "…").XAdvance > maxWidth) shown = shown[..^1];
            shown = shown.TrimEnd() + "…";
        }
        tex = api.Gui.TextTexture.GenTextTexture(shown, font);
        textCache[key] = tex;
        return tex;
    }

    public override void Dispose()
    {
        base.Dispose();
        foreach (var t in textCache.Values) t.Dispose();
        textCache.Clear();
        hoverTex?.Dispose();
    }
}
