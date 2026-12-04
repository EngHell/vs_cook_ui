using System;
using System.Collections.Generic;
using System.Linq;
using CookUi.Compat.AculinaryArtillery;
using CookUi.Compat.ElectricalProgressive;
using CookUi.Compat.HydrateOrDiedrate;
using CookUi.Compat.StoneBakeOven;
using CookUi.Oven;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace CookUi;

/// <summary>
/// Client-only mod: shows which recipes an open cooking station can make, and how the oven being
/// looked at is baking. Stations, recipe sources and ovens are registered through
/// <see cref="RegisterStation"/>, <see cref="RegisterRecipeSource"/> and <see cref="RegisterOven"/>,
/// the same way for vanilla, for built-in mod compat and for other mods (see Core/Api.cs and
/// Core/OvenApi.cs).
/// </summary>
public class CookUiModSystem : ModSystem
{
    /// <summary>Station id of the vanilla firepit (pot, or any container with cooking slots).</summary>
    public const string FirepitStationId = "firepit";

    /// <summary>Oven id of the vanilla clay oven.</summary>
    public const string ClayOvenId = "clayoven";

    private ICoreClientAPI? capi;
    private CookUiConfig? config;
    private readonly List<ICookingStation> stations = new();
    private readonly Dictionary<string, List<IRecipeSource>> sources = new();
    private readonly List<IFoodStat> foodStats = new();
    private readonly Dictionary<string, RecipeWindow> windows = new();
    /// <summary>Cook UI's own ovens first, then other mods' (asked in reverse, so theirs win).</summary>
    private readonly List<IOvenStation> ovens = new();
    private int builtInOvens;
    private OvenHud? ovenHud;
    private long tickListenerId;

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    /// <summary>
    /// Adds a station (a dialog the recipe panel attaches to). Safe to call at any point on the
    /// client, before or after Cook UI started; a station without sources never shows anything.
    /// </summary>
    public void RegisterStation(ICookingStation station)
    {
        if (stations.Any(s => s.Id == station.Id))
        {
            capi?.Logger.Warning("[cookui] Station '{0}' is already registered; ignoring the new one.", station.Id);
            return;
        }
        stations.Add(station);
    }

    /// <summary>
    /// Adds recipes to a station, existing or registered later. Several sources can serve one
    /// station: each answers for the contents it recognises (pot vs saucepan in a firepit...).
    /// </summary>
    public void RegisterRecipeSource(string stationId, IRecipeSource source)
    {
        if (!sources.TryGetValue(stationId, out var list)) sources[stationId] = list = new List<IRecipeSource>();
        list.Add(source);
    }

    /// <summary>
    /// Adds something food gives besides satiety and health (hydration...), shown in the recipe
    /// panel's tooltips on every station. Safe to call at any point on the client.
    /// </summary>
    public void RegisterFoodStat(IFoodStat stat)
    {
        if (foodStats.Any(s => s.Id == stat.Id))
        {
            capi?.Logger.Warning("[cookui] Food stat '{0}' is already registered; ignoring the new one.", stat.Id);
            return;
        }
        foodStats.Add(stat);
    }

    /// <summary>
    /// Adds an oven to the oven panel. Safe to call at any point on the client. Other mods' ovens
    /// are asked before Cook UI's own, and later ones before earlier ones, so a mod can take over a
    /// block entity type that is already handled (a subclass of the clay oven...).
    /// </summary>
    public void RegisterOven(IOvenStation oven) => AddOven(oven, builtIn: false);

    private void AddOven(IOvenStation oven, bool builtIn)
    {
        if (ovens.Any(o => o.Id == oven.Id))
        {
            capi?.Logger.Warning("[cookui] Oven '{0}' is already registered; ignoring the new one.", oven.Id);
            return;
        }
        if (builtIn) ovens.Insert(builtInOvens++, oven);
        else ovens.Add(oven);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        config = CookUiConfig.Load(api);

        RegisterStation(new FirepitStation());
        RegisterRecipeSource(FirepitStationId, CookingRecipeSource.Vanilla(api));

        AddOven(new ClayOvenStation(), builtIn: true);

        // Stations that cook pots the firepit's way, so they take the firepit's recipe sources.
        var potStations = new List<string> { FirepitStationId };

        if (api.ModLoader.IsModEnabled(EStoveStation.ModId))
        {
            RegisterStation(new EStoveStation());
            RegisterRecipeSource(EStoveStation.StationId, CookingRecipeSource.Vanilla(api));
            potStations.Add(EStoveStation.StationId);
            AddOven(new EOvenStation(), builtIn: true);
        }

        if (api.ModLoader.IsModEnabled(SbOven.ModId))
        {
            RegisterStation(new CookingSpaceStation());
            RegisterRecipeSource(CookingSpaceStation.StationId, CookingRecipeSource.Vanilla(api));
            potStations.Add(CookingSpaceStation.StationId);
            AddOven(new BakingSpaceStation(), builtIn: true);
        }

        if (api.ModLoader.IsModEnabled(Aca.ModId))
        {
            foreach (var id in potStations) RegisterRecipeSource(id, new SimmerRecipeSource(api));
            RegisterStation(new MixingBowlStation());
            // The bowl doesn't care whether the pot is dirty (BlockEntityMixingBowl.GetMatchingMixingRecipe).
            RegisterRecipeSource(MixingBowlStation.StationId,
                new CookingRecipeSource(api, () => Aca.MixingRecipes(api), dirtyPotsMakeFood: true));
            RegisterRecipeSource(MixingBowlStation.StationId, new KneadingRecipeSource(api));
        }

        if (api.ModLoader.IsModEnabled(HydrationStat.ModId)) RegisterFoodStat(new HydrationStat());

        ovenHud = new OvenHud(api, config, ovens);

        // Cheap poll: finds open station dialogs and refreshes only when contents change.
        tickListenerId = api.Event.RegisterGameTickListener(_ => Tick(), 100);
    }

    private void Tick()
    {
        if (capi == null || config == null) return;
        foreach (var station in stations)
        {
            if (!windows.TryGetValue(station.Id, out var window))
            {
                // Created lazily, so stations registered by other mods at any time are picked up.
                if (!sources.TryGetValue(station.Id, out var list)) sources[station.Id] = list = new List<IRecipeSource>();
                windows[station.Id] = window = new RecipeWindow(capi, config, station, list, foodStats);
            }
            try
            {
                window.Update();
            }
            catch (Exception e)
            {
                capi.Logger.Error("[cookui] Station '{0}' failed to update: {1}", station.Id, e);
            }
        }
        try
        {
            ovenHud?.Update();
        }
        catch (Exception e)
        {
            capi.Logger.Error("[cookui] Oven panel failed to update: {0}", e);
        }
    }

    public override void Dispose()
    {
        capi?.Event.UnregisterGameTickListener(tickListenerId);
        foreach (var w in windows.Values)
        {
            w.TryClose();
            w.Dispose();
        }
        windows.Clear();
        ovenHud?.TryClose();
        ovenHud?.Dispose();
        ovenHud = null;
    }
}
