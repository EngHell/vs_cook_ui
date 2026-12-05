using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace CookUi;

/// <summary>
/// Turns sources' <see cref="RecipeMatch"/> data into what the panel draws. Every presentation
/// choice lives here: ordering, icons and their rotation, mosaics, amount labels, colours and
/// all tooltip text. Sources have no say in any of it.
/// </summary>
internal sealed class RowBuilder
{
    private readonly IReadOnlyList<IFoodStat> stats;

    /// <param name="stats">Extra food stats to show next to satiety; may grow later.</param>
    public RowBuilder(IReadOnlyList<IFoodStat> stats) => this.stats = stats;

    /// <summary>Rows for <paramref name="matches"/>, best first, each exactly <paramref name="slotCount"/> wide.</summary>
    public List<RowView> Build(IEnumerable<RecipeMatch> matches, int slotCount) =>
        matches
            .OrderBy(m => Rank(m.State))
            .ThenBy(m => m.Slots.Count(s => s.Role == SlotRole.Required))
            .ThenBy(ResultName, StringComparer.OrdinalIgnoreCase)
            .Select(m => Row(m, slotCount))
            .ToList();

    private static int Rank(MatchState state) => state switch
    {
        MatchState.Ready => 0,
        MatchState.TooMuch or MatchState.WrongAmounts => 1,
        _ => 2,
    };

    private static string ResultName(RecipeMatch m) => m.Name ?? IngredientResolver.SafeName(m.Output);

    private RowView Row(RecipeMatch m, int slotCount)
    {
        var slots = new List<SlotView>();
        bool meal = m.Nutrition != null;
        var source = m.Slots.Take(slotCount).ToList();
        for (int i = 0; i < source.Count; i++)
        {
            var slot = source[i];
            switch (slot.Role)
            {
                case SlotRole.Filled:
                    slots.Add(Filled(slot, meal));
                    break;
                case SlotRole.Required:
                    slots.Add(Required(slot.Options, meal));
                    break;
                default:
                    // Optional slots offering the same choice are laid out together.
                    int end = i + 1;
                    while (end < source.Count && source[end].Role == SlotRole.Optional && source[end].Options == slot.Options) end++;
                    slots.AddRange(OptionalRun(slot.Options, end - i, meal));
                    i = end - 1;
                    break;
            }
        }
        while (slots.Count < slotCount) slots.Add(SlotView.Empty());

        // Name the recipe in the list windows' titles.
        string recipe = ResultName(m);
        foreach (var view in slots)
        {
            if (view.Variants is { } build) view.Variants = () =>
            {
                var v = build();
                v.Title = Lang.Get("cookui:variants-title", recipe, v.Title);
                return v;
            };
        }

        return new RowView { Result = Result(m), State = m.State, Ingredients = slots };
    }

    private SlotView Filled(IngredientSlot slot, bool meal)
    {
        if (slot.Stack == null) return SlotView.Empty();
        var tooltip = new StringBuilder(IngredientResolver.SafeName(slot.Stack));
        if (slot.Satiety is { } sat) tooltip.Append('\n').Append(Lang.Get("cookui:sat-each", RecipeFormat.Round(sat)));
        if (slot.Health is { } hp && hp != 0) tooltip.Append('\n').Append(Lang.Get("cookui:health-each", RecipeFormat.Signed(hp)));
        if (meal)
        {
            foreach (var stat in stats)
            {
                float v = stat.Amount(slot.CookedAs ?? slot.Stack);
                if (v != 0) tooltip.Append('\n').Append(Lang.Get("cookui:stat-each", stat.Name, RecipeFormat.Round(v)));
            }
        }
        if (slot.AmountPerBatch is { } per) tooltip.Append('\n').Append(Lang.Get("cookui:per-batch", RecipeFormat.AmountOf(slot.Stack, per)));
        return new SlotView
        {
            Kind = SlotKind.Present,
            Icon = slot.Stack,
            Tooltip = tooltip.ToString(),
            Count = RecipeFormat.AmountLabel(slot.Stack),
            Warn = slot.AmountWrong,
        };
    }

    /// <summary>A still-needed slot: one kind (rotating through its categories) or any of several kinds.</summary>
    private SlotView Required(List<IngredientOption>? options, bool meal)
    {
        if (options == null || options.Count == 0) return new SlotView { Kind = SlotKind.Required };
        if (options.Count == 1) return Ghost(SlotKind.Required, options[0], meal);

        // Several kinds: rotate through one icon per kind, each listed with its amount.
        var icons = new List<ItemStack>();
        var labels = new List<string>();
        var amounts = new HashSet<string?>();
        foreach (var opt in options)
        {
            var info = IngredientIcons.Describe(opt);
            if (info.Icon == null) continue;
            string? amount = Amount(opt, info);
            amounts.Add(amount);
            icons.Add(info.Icon);
            labels.Add(amount == null ? info.Label : info.Label + " (" + amount + ")");
        }

        var kinds = options.Select(o => (o, Heading(o))).ToList();
        return new SlotView
        {
            Kind = SlotKind.Required,
            VariantCount = options.Sum(o => o.Accepts.Count),
            Variants = () => Variants(Lang.Get("cookui:variants-needed"), kinds, meal),
            Icon = icons.FirstOrDefault(),
            Cycle = icons.Count > 1 ? icons : null,
            Categories = labels.Count > 1 ? labels : null,
            Tooltip = labels.Count == 1 ? Lang.Get("cookui:slot-needed", labels[0]) : Lang.Get("cookui:slot-needed-any"),
            Count = amounts.Count == 1 ? amounts.First() : null,
        };
    }

    /// <summary>
    /// <paramref name="count"/> optional slots offering the same kinds. If every kind can have its
    /// own slot, each slot shows one kind (round-robin, within each kind's limit); otherwise every
    /// slot accepts any kind and draws a small mosaic of them.
    /// </summary>
    private IEnumerable<SlotView> OptionalRun(List<IngredientOption>? options, int count, bool meal)
    {
        if (options == null || options.Count == 0)
        {
            for (int i = 0; i < count; i++) yield return SlotView.Empty();
            yield break;
        }

        if (options.Count <= count)
        {
            var left = options.Select(o => o.Limit ?? int.MaxValue).ToArray();
            int made = 0;
            bool added = true;
            while (made < count && added)
            {
                added = false;
                for (int i = 0; i < options.Count && made < count; i++)
                {
                    if (left[i] <= 0) continue;
                    left[i]--;
                    made++;
                    added = true;
                    yield return Ghost(SlotKind.Optional, options[i], meal);
                }
            }
            for (; made < count; made++) yield return SlotView.Empty();
            yield break;
        }

        // No corner amount on mosaic slots (it would cover the "+N" cell): each line carries its own.
        var choices = options.Select(o => Ghost(SlotKind.Optional, o, meal)).ToList();
        var tooltip = new StringBuilder(Lang.Get("cookui:slot-optional-any"));
        for (int i = 0; i < options.Count; i++)
        {
            var opt = options[i];
            string label = IngredientIcons.Describe(opt).Label;
            if (choices[i].Count != null) label += " (" + choices[i].Count + ")";
            string limit = opt.Limit?.ToString() ?? "∞";
            tooltip.Append('\n').Append(opt.Satiety is { } s
                ? Lang.Get("cookui:slot-choice-sat", label, limit, RecipeFormat.Range(s.min, s.max))
                : Lang.Get("cookui:slot-choice", label, limit));
        }
        string text = tooltip.ToString();
        var kinds = options.Select(o => (o, Heading(o))).ToList();
        int variantCount = options.Sum(o => o.Accepts.Count);
        for (int i = 0; i < count; i++)
        {
            yield return new SlotView
            {
                Kind = SlotKind.Optional, Choices = choices, Tooltip = text,
                VariantCount = variantCount,
                Variants = () => Variants(Lang.Get("cookui:variants-optional"), kinds, meal),
            };
        }
    }

    /// <summary>A shadow icon for one kind of ingredient.</summary>
    private SlotView Ghost(SlotKind kind, IngredientOption opt, bool meal)
    {
        var info = IngredientIcons.Describe(opt);
        bool rotates = info.Categories.Count > 1;
        var tooltip = new StringBuilder(Lang.Get(kind == SlotKind.Required ? "cookui:slot-needed" : "cookui:slot-optional", info.Label));
        if (opt.Satiety is { } s) tooltip.Append('\n').Append(Lang.Get("cookui:sat-each", RecipeFormat.Range(s.min, s.max)));
        if (meal)
        {
            foreach (var stat in stats)
            {
                if (StatRange(stat, opt, opt.Accepts) is { } r)
                    tooltip.Append('\n').Append(Lang.Get("cookui:stat-each", stat.Name, RecipeFormat.Range(r.min, r.max)));
            }
        }
        string? amount = Amount(opt, info);
        string title = amount == null ? info.Label : info.Label + " (" + amount + ")";
        return new SlotView
        {
            Kind = kind,
            VariantCount = opt.Accepts.Count,
            // One group per kind of item; kinds of a single item share a group without heading.
            Variants = () => Variants(title, info.Categories.Select(c => (opt, c.Items.Count > 1 ? c.Name : null, c.Items)), meal),
            Icon = info.Icon,
            Cycle = rotates ? info.Categories.Select(c => c.Icon).ToList() : null,
            Categories = rotates ? info.Categories.Select(c => c.Name).ToList() : null,
            CategoryValues = rotates && meal ? StatValues(info.Categories, opt) : null,
            Tooltip = tooltip.ToString(),
            Count = amount,
        };
    }

    /// <summary>"Vegetables (1)" or "Fruit, up to 2": a kind among several in a slot.</summary>
    private static string Heading(IngredientOption opt)
    {
        var info = IngredientIcons.Describe(opt);
        string label = Amount(opt, info) is { } amount ? info.Label + " (" + amount + ")" : info.Label;
        return opt.Limit is { } limit ? Lang.Get("cookui:variants-limit", label, limit) : label;
    }

    private SlotVariants Variants(string title, List<(IngredientOption opt, string heading)> kinds, bool meal) =>
        Variants(title, kinds.Select(k => (k.opt, (string?)k.heading, k.opt.Accepts)), meal);

    /// <summary>
    /// The list window's content: every item of each group with its satiety and food stats, in
    /// columns that only appear when some item has a value for them.
    /// </summary>
    private SlotVariants Variants(string title, IEnumerable<(IngredientOption opt, string? heading, List<ItemStack> items)> groups, bool meal)
    {
        var raw = new List<(string? heading, List<(ItemStack stack, float? sat, float[] stats)> items)>();
        foreach (var (opt, heading, items) in groups)
        {
            var index = new Dictionary<ItemStack, int>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < opt.Accepts.Count; i++) index.TryAdd(opt.Accepts[i], i);
            var list = items.Select(s =>
            {
                int at = index.TryGetValue(s, out int k) ? k : -1;
                float? sat = at >= 0 && opt.SatietyEach != null && at < opt.SatietyEach.Count ? opt.SatietyEach[at] : null;
                var cooked = at >= 0 && opt.CookedAs != null && at < opt.CookedAs.Count ? opt.CookedAs[at] : s;
                float[] values = meal ? stats.Select(st => st.Amount(cooked)).ToArray() : new float[stats.Count];
                return (s, sat, values);
            }).ToList();
            // Consecutive groups without heading become one.
            if (heading == null && raw.Count > 0 && raw[^1].heading == null) raw[^1].items.AddRange(list);
            else raw.Add((heading, list));
        }

        var all = raw.SelectMany(g => g.items).ToList();
        bool showSat = all.Any(i => i.sat != null);
        var shownStats = Enumerable.Range(0, stats.Count).Where(k => all.Any(i => i.stats[k] != 0)).ToList();
        var columns = new List<string>();
        if (showSat) columns.Add(Lang.Get("cookui:variants-sat"));
        columns.AddRange(shownStats.Select(k => stats[k].Name));

        return new SlotVariants
        {
            Title = title,
            Columns = columns,
            Groups = raw.Select(g => new VariantGroup(g.heading, g.items.Select(i =>
            {
                var values = new List<string?>();
                if (showSat) values.Add(i.sat is { } v ? RecipeFormat.Round(v) : null);
                values.AddRange(shownStats.Select(k => i.stats[k] != 0 ? RecipeFormat.Round(i.stats[k]) : null));
                return new VariantItem(i.stack, IngredientResolver.SafeName(i.stack), values.ToArray());
            }).ToList())).ToList(),
        };
    }

    /// <summary>
    /// Each kind's food stats ("750", or "750 · 12" with several stats), so the kinds can be
    /// compared; the slot's own stat lines name them. Null if no kind has any.
    /// </summary>
    private List<string?>? StatValues(List<IngredientCategory> categories, IngredientOption opt)
    {
        var values = categories.Select(c =>
        {
            var parts = stats.Select(s => StatRange(s, opt, c.Items))
                .Where(r => r != null).Select(r => RecipeFormat.Range(r!.Value.min, r.Value.max)).ToList();
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }).ToList();
        return values.Any(v => v != null) ? values : null;
    }

    /// <summary>
    /// Least and most of <paramref name="stat"/> that <paramref name="items"/> (from the option's
    /// Accepts) add to one serving, or null if none adds any.
    /// </summary>
    private static (float min, float max)? StatRange(IFoodStat stat, IngredientOption opt, List<ItemStack> items)
    {
        if (items.Count == 0) return null;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var item in items)
        {
            int at = opt.CookedAs == null ? -1 : opt.Accepts.FindIndex(s => ReferenceEquals(s, item));
            float v = stat.Amount(at >= 0 && at < opt.CookedAs!.Count ? opt.CookedAs[at] : item);
            min = Math.Min(min, v);
            max = Math.Max(max, v);
        }
        return min == 0 && max == 0 ? null : (min, max);
    }

    /// <summary>Stat lines of a result: per serving of a meal, else per litre or item of what it makes.</summary>
    private void AppendStats(StringBuilder sb, RecipeMatch m)
    {
        foreach (var stat in stats)
        {
            if (m.Nutrition == null)
            {
                float v = stat.Amount(m.Output);
                if (v != 0) sb.Append('\n').Append(Lang.Get(
                    RecipeFormat.IsLiquid(m.Output) ? "cookui:stat-per-litre" : "cookui:stat-per-item", stat.Name, RecipeFormat.Round(v)));
                continue;
            }

            float min = 0, max = 0;
            bool needed = false;
            foreach (var slot in m.Slots)
            {
                if (slot.Role == SlotRole.Filled && slot.Stack != null)
                {
                    float v = stat.Amount(slot.CookedAs ?? slot.Stack);
                    min += v;
                    max += v;
                }
                else if (slot.Role == SlotRole.Required && slot.Options is { Count: > 0 } options)
                {
                    needed = true;
                    var ranges = options.Select(o => StatRange(stat, o, o.Accepts) ?? (min: 0f, max: 0f)).ToList();
                    min += ranges.Min(r => r.min);
                    max += ranges.Max(r => r.max);
                }
            }
            if (min == 0 && max == 0) continue;
            sb.Append('\n').Append(Lang.Get(needed ? "cookui:stat-finished" : "cookui:stat-each", stat.Name, RecipeFormat.Range(min, max)));
        }
    }

    private static string? Amount(IngredientOption opt, IngredientInfo info)
    {
        if (opt.Amount is not { } amount) return null;
        var like = info.Icon ?? opt.Accepts.FirstOrDefault();
        return like == null ? amount.ToString() : RecipeFormat.AmountOf(like, amount);
    }

    private SlotView Result(RecipeMatch m)
    {
        var icon = m.Output.Clone();
        icon.StackSize = 1;
        bool made = m.State is MatchState.Ready or MatchState.TooMuch;
        string? amount = !made ? null : m.MakesServings ? m.Makes.ToString() : RecipeFormat.AmountOf(icon, m.Makes);
        int missing = m.Slots.Count(s => s.Role == SlotRole.Required);

        string status = m.State switch
        {
            MatchState.Ready when m.MakesServings => Lang.Get("cookui:servings", m.Makes),
            MatchState.Ready when m.Batches > 1 => Lang.Get("cookui:makes-batches", amount, m.Batches),
            MatchState.Ready => Lang.Get("cookui:makes", amount),
            MatchState.TooMuch => Lang.Get("cookui:too-much", m.Makes),
            MatchState.WrongAmounts => Lang.Get(m.AmountRule switch
            {
                AmountRule.SameMultiple => "cookui:amount-same-multiple",
                AmountRule.AtLeast => "cookui:amount-at-least",
                _ => "cookui:ratio-wrong",
            }),
            _ => Lang.Get("cookui:needs-more", missing),
        };

        var tooltip = new StringBuilder(ResultName(m)).Append('\n').Append(status);
        if (m.Nutrition is { IsEmpty: false } n) AppendNutrition(tooltip, m, n);
        AppendStats(tooltip, m);

        return new SlotView
        {
            Kind = SlotKind.Present,
            Icon = m.Output,
            Tooltip = tooltip.ToString(),
            Count = amount,
            Warn = m.State == MatchState.TooMuch,
        };
    }

    private static void AppendNutrition(StringBuilder sb, RecipeMatch m, MealNutrition n)
    {
        if (n.NeededMax <= 0)
        {
            // Everything required is in: these are the real numbers.
            if (m.State == MatchState.Ready && m.MakesServings)
                sb.Append('\n').Append(Lang.Get("cookui:sat-ready", RecipeFormat.Round(n.Confirmed), RecipeFormat.Round(n.Confirmed * m.Makes)));
            else
                sb.Append('\n').Append(Lang.Get("cookui:sat-per-serving", RecipeFormat.Round(n.Confirmed)));
        }
        else
        {
            if (n.Confirmed > 0) sb.Append('\n').Append(Lang.Get("cookui:sat-so-far", RecipeFormat.Round(n.Confirmed)));
            sb.Append('\n').Append(Lang.Get("cookui:sat-finished",
                RecipeFormat.Range(n.Confirmed + n.NeededMin, n.Confirmed + n.NeededMax)));
        }

        foreach (var kv in n.ByCategory.OrderByDescending(kv => kv.Value))
        {
            string cat = Lang.Get("foodcategory-" + kv.Key.ToString().ToLowerInvariant());
            sb.Append('\n').Append(Lang.Get("nutrition-facts-line-satiety", cat, RecipeFormat.Round(kv.Value)));
        }

        if (n.Health != 0) sb.Append('\n').Append(Lang.Get("cookui:health-each", RecipeFormat.Signed(n.Health)));
        if (n.OptionalMax > 0) sb.Append('\n').Append(Lang.Get("cookui:sat-extras", RecipeFormat.Round(n.OptionalMax)));
    }
}
