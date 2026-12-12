using System;
using System.Collections.Generic;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using UnityEngine;

namespace SurvivalLog.CookQueue;

internal static class StoveOps
{
    private const int DarkDishId = 100;

    public static Furniture FindStove(long furnitureId)
    {
        var am = IngredientPool.AM();
        if (am == null) return null;
        try { return am.GetAgent(furnitureId)?.TryCast<Furniture>(); }
        catch { return null; }
    }

    public static CookingComponent Comp(Furniture f) => AgentTools.GetAgentComponent<CookingComponent>(f);

    public static Config_FurnitureCook CookCfg(CookingComponent c) => c.GetCookFurnitureConfig();

    public static List<ItemData> Bench(Furniture f) => BenchList(IngredientPool.IM(), f.InstanceId);

    public static bool HeatOk(CookingComponent c, Config_FurnitureCook cfg, out string pauseReason)
    {
        pauseReason = "";
        var slots = c.GetFuelSlots();
        if (cfg.CookType == 1 && (slots == null || slots.Count == 0))
        {
            pauseReason = "燃料不足";
            return false;
        }
        if (cfg.CookType == 2 && World()?._PowerManager?.IsPowerOff() == true)
        {
            pauseReason = "停电";
            return false;
        }
        return true;
    }

    public static int FuelPercent(CookingComponent c)
    {
        if (c.GetCookFurnitureConfig().CookType != 1) return 100;
        var slots = c.GetFuelSlots();
        if (slots == null || slots.Count == 0) return 0;
        return (int)((1 - slots[0].BurnProgress) * 100);
    }

    public static float CookDuration(int recipeId, Config_FurnitureCook cfg)
    {
        var recipe = IngredientPool.CM().Get_Config_CookingRecipe(recipeId);
        return recipe.CookTime / (cfg.SpeedRate > 0 ? cfg.SpeedRate : 1f);
    }

    public static bool MoveToBench(long furnId, List<long> ids, Dictionary<long, long> origOwner, out List<long> benchIds)
    {
        var im = IngredientPool.IM();
        var seen = new HashSet<long>();
        foreach (var item in BenchList(im, furnId)) seen.Add(item.InstanceId);
        var brought = new List<long>();
        benchIds = new List<long>();
        foreach (var id in ids)
        {
            var item = ItemOf(im, id);
            if (item == null) break;
            long owner = item.OwnerId;
            int configId = item.ItemConfigId;
            if (owner == 0) break;
            origOwner[id] = owner;
            try { im.OnCookingQuickMoveSilent(id, owner, furnId); }
            catch { }
            long arrived = 0;
            foreach (var benchItem in BenchList(im, furnId))
            {
                if (!seen.Add(benchItem.InstanceId)) continue;
                brought.Add(benchItem.InstanceId);
                origOwner[benchItem.InstanceId] = owner;
                if (arrived == 0 && benchItem.ItemConfigId == configId) arrived = benchItem.InstanceId;
            }
            if (arrived == 0) break;
            benchIds.Add(arrived);
        }
        if (benchIds.Count == ids.Count) return true;
        MoveBack(furnId, brought, origOwner);
        return false;
    }

    public static bool MoveBack(long furnId, IEnumerable<long> ids, Dictionary<long, long> origOwner)
    {
        var im = IngredientPool.IM();
        var groups = new Dictionary<long, List<long>>();
        foreach (var id in ids)
        {
            if (!origOwner.TryGetValue(id, out var owner) || OwnerOf(im, id) != furnId) continue;
            if (!groups.TryGetValue(owner, out var list)) groups[owner] = list = new List<long>();
            list.Add(id);
        }
        bool all = true;
        foreach (var group in groups)
        {
            try { im.TryQuickMoveItems(ToIl2Cpp(group.Value), furnId, group.Key, true); }
            catch { }
            if (OnBench(im, furnId, group.Value) > 0) all = false;
        }
        return all;
    }

    public static bool Validate(Furniture f, int recipeId, Config_FurnitureCook cfg)
    {
        try
        {
            var matched = f.ValidateClientRecipeIds(IdList(recipeId), IngredientPool.IM().GetItemDataList(f.InstanceId), cfg);
            if (matched == null) return false;
            for (int i = 0; i < matched.Count; i++)
                if (matched[i] == recipeId) return true;
            return false;
        }
        catch { return false; }
    }

    public static bool Start(Furniture f, int recipeId, float cookDuration, out bool dark)
    {
        var data = new CookingStartData { RecipeIds = IdList(recipeId), CookDuration = cookDuration };
        try { EventDispatcherTools.NotifyInstance<CookingStartData>(f.InstanceId, EnumNotify_Cooking.CookingStart, data); }
        catch { }
        var comp = Comp(f);
        dark = comp.MatchedRecipeId == DarkDishId;
        return !dark && comp.State == CookingState.Running;
    }

    public static void Stop(Furniture f) =>
        EventDispatcherTools.NotifyInstance(f.InstanceId, EnumNotify_Cooking.CookingStop);

    public static bool CanCollect(Furniture f) =>
        IngredientPool.IM().CanMoveAllInto(f.InstanceId, BagId());

    public static void Collect(Furniture f) => f.DoCookingProductPickup();

    public static float NowHours()
    {
        var time = World()?._GameTimeManager;
        return time == null ? 0f : time.GetTotalSeconds() / 3600f;
    }

    public static bool Move(long id, long from, long to)
    {
        var im = IngredientPool.IM();
        try { im.TryQuickMoveItems(ToIl2Cpp(new List<long> { id }), from, to, true); }
        catch { }
        return OwnerOf(im, id) != from;
    }

    public static int Drop(Furniture f, IEnumerable<ItemData> items)
    {
        var drop = World()?._DropItemManager;
        Vector3 pos = AgentTools.GetAgentComponent<TransformComponent>(f)?.Position ?? Vector3.zero;
        int ok = 0;
        foreach (var item in items)
        {
            try { if (drop.DropItemFromBagAt(item.InstanceId, pos, f.MapConfigId)) ok++; }
            catch { }
        }
        return ok;
    }

    public static int ReturnToBag(Furniture f, IEnumerable<ItemData> items)
    {
        var im = IngredientPool.IM();
        long bagId = BagId();
        int ok = 0;
        foreach (var item in items)
        {
            try { if (im.TryReturnCookingIngredientToBag(item, bagId, item.OrigBagPos)) ok++; }
            catch { }
        }
        return ok;
    }

    private static BattleLogicWorld World()
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return null;
        try { return BaseSingleton<BattleLogicWorld>.Instance; } catch { return null; }
    }

    private static long BagId()
    {
        try { return ActionDispatcher.GetLeadingRoleAgentId(); } catch { return 0; }
    }

    private static ItemData ItemOf(ItemManager im, long id)
    {
        try { return im.GetItemData(id); } catch { return null; }
    }

    private static long OwnerOf(ItemManager im, long id)
    {
        var item = ItemOf(im, id);
        return item == null ? 0 : item.OwnerId;
    }

    private static int OnBench(ItemManager im, long furnId, IEnumerable<long> ids)
    {
        int n = 0;
        foreach (var id in ids)
            if (OwnerOf(im, id) == furnId) n++;
        return n;
    }

    private static Il2CppSystem.Collections.Generic.List<ItemData> BenchItems(ItemManager im, long furnId)
    {
        try { return im.GetItemDataList(furnId); } catch { return null; }
    }

    private static List<ItemData> BenchList(ItemManager im, long furnId)
    {
        var bench = new List<ItemData>();
        var items = BenchItems(im, furnId);
        if (items == null) return bench;
        for (int i = 0; i < items.Count; i++)
            if (items[i] != null) bench.Add(items[i]);
        return bench;
    }

    private static Il2CppSystem.Collections.Generic.List<int> IdList(int id)
    {
        var list = new Il2CppSystem.Collections.Generic.List<int>();
        list.Add(id);
        return list;
    }

    private static Il2CppSystem.Collections.Generic.List<long> ToIl2Cpp(List<long> src)
    {
        var dst = new Il2CppSystem.Collections.Generic.List<long>(src.Count);
        foreach (var v in src) dst.Add(v);
        return dst;
    }
}
