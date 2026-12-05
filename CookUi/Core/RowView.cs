using System.Collections.Generic;
using Vintagestory.API.Common;

namespace CookUi;

// What the panel draws. Built only by RowBuilder from sources' RecipeMatch data.

internal enum SlotKind { Empty, Present, Required, Optional }

/// <summary>One square in a recipe row: an item icon, a small amount label and a hover text.</summary>
internal sealed class SlotView
{
    public SlotKind Kind;
    public ItemStack? Icon;
    public string? Tooltip;
    /// <summary>Lines listed after <see cref="Tooltip"/>, one per <see cref="Cycle"/> entry; the shown one is highlighted.</summary>
    public List<string>? Categories;
    /// <summary>Right-aligned values next to each of <see cref="Categories"/> (their food stats), if any.</summary>
    public List<string?>? CategoryValues;
    public string? Count;
    /// <summary>Amount is wrong; count is drawn in orange.</summary>
    public bool Warn;
    /// <summary>Drawn as a 2×2 mosaic of these instead of <see cref="Icon"/>, "+N" in the last cell past 4.</summary>
    public List<SlotView>? Choices;
    /// <summary>The icon rotates through these instead of always showing <see cref="Icon"/>.</summary>
    public List<ItemStack>? Cycle;
    /// <summary>How many different items may go here; above 1, clicking lists them all.</summary>
    public int VariantCount;
    /// <summary>Builds that list (only when clicked).</summary>
    public System.Func<SlotVariants>? Variants;

    public static SlotView Empty() => new() { Kind = SlotKind.Empty };
}

/// <summary>Everything that may go in one slot, for the list window.</summary>
internal sealed class SlotVariants
{
    public required string Title;
    /// <summary>Value column names ("Sat.", "Hydration"...).</summary>
    public required List<string> Columns;
    public required List<VariantGroup> Groups;
}

/// <summary>Items of one kind; <see cref="Heading"/> is null for a group that needs none.</summary>
internal sealed record VariantGroup(string? Heading, List<VariantItem> Items);

/// <summary>One item: its icon, name and a value (or nothing) per column.</summary>
internal sealed record VariantItem(ItemStack Icon, string Name, string?[] Values);

internal sealed class RowView
{
    public required SlotView Result;
    public required MatchState State;
    public required List<SlotView> Ingredients;
}
