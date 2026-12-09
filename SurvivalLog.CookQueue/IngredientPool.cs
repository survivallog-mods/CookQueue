using System;
using System.Collections.Generic;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using UnityEngine;

namespace SurvivalLog.CookQueue;

internal struct IngredientCandidate
{
    public long Id;
    public int ConfigId;
    public int SubCategory;
    public int Tier;
    public int TimeLeft;
    public int Count;
}

internal static class IngredientPool
{
    private static readonly HashSet<int> NonStorageBagIds = new()
    {
        1008, 1009, 1010, 2003, 3001, 1050, 1060, 1014, 10001, 10004,
        5001, 5002, 5003, 5004, 5005, 5006, 5007, 5008, 5009, 5011,
        5014, 5015, 5017, 5020, 115004,
    };

    private static readonly HashSet<int> NonStorageFurnitureIds = new()
    {
        313, 80033, 80164, 1024, 1025, 1026, 1027, 1028, 42033, 66196, 330, 384, 389, 9126,
    };

    private static readonly Dictionary<int, ItemMeta> ItemMetas = new();
    private static readonly ItemMeta NotCookable = new();
    private static List<long> _furnitureOwners = new();
    private static float _furnitureScanAt = -999f;

    private sealed class ItemMeta
    {
        public bool Cookable;
        public int SubCategory;
        public int Tier;
    }

    private static BattleLogicWorld World()
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return null;
        try { return BaseSingleton<BattleLogicWorld>.Instance; } catch { return null; }
    }

    internal static ItemManager IM() => World()?._ItemManager;

    internal static AgentManager AM() => World()?._AgentManager;

    internal static ConfigManager CM()
    {
        if (!BaseSingleton<ConfigManager>.IsInstanceCreated) return null;
        try { return BaseSingleton<ConfigManager>.Instance; } catch { return null; }
    }

    internal static List<long> StorageOwners()
    {
        var owners = new List<long>();
        long bagOwner = 0;
        try { bagOwner = ActionDispatcher.GetLeadingRoleAgentId(); } catch { }
        if (bagOwner != 0) owners.Add(bagOwner);
        owners.AddRange(FurnitureOwners());
        return owners;
    }

    private static List<long> FurnitureOwners()
    {
        var now = Time.unscaledTime;
        if (now - _furnitureScanAt < 5f) return _furnitureOwners;
        _furnitureScanAt = now;
        var fresh = new List<long>();
        try
        {
            var am = AM();
            var dict = CM()?._Config_Furniture_Dict;
            int mapId = 0;
            try { mapId = am.GetHomeMapId(); } catch { }
            Il2CppSystem.Collections.Generic.List<Furniture> withBag = null;
            if (mapId != 0 && dict != null)
                try { withBag = am.GetFurnituresWithBag(mapId, true, false, false); } catch { }
            if (withBag == null) return _furnitureOwners = fresh;
            for (int i = 0; i < withBag.Count; i++)
            {
                Furniture furn = null;
                try { furn = withBag[i]; } catch { continue; }
                if (furn == null || !IsStorage(furn, dict)) continue;
                long ownerId = 0;
                try { ownerId = furn.InstanceId; } catch { }
                if (ownerId != 0) fresh.Add(ownerId);
            }
        }
        catch (Exception e)
        {
            CookQueuePlugin.Log.LogWarning("[CookQueue.Pool] 储物容器扫描异常: " + e.Message);
        }
        return _furnitureOwners = fresh;
    }

    private static bool IsStorage(Furniture furn, Il2CppSystem.Collections.Generic.Dictionary<int, Config_Furniture> dict)
    {
        int cfgId;
        try { cfgId = furn.AgentConfigId; } catch { return false; }
        if (NonStorageFurnitureIds.Contains(cfgId)) return false;
        Config_Furniture cfg = null;
        try { dict.TryGetValue(cfgId, out cfg); } catch { }
        int bagId = 0, cookId = 0;
        try { if (cfg != null) { bagId = cfg.BagId; cookId = cfg.CookFurnitureID; } } catch { }
        if (bagId <= 0 || NonStorageBagIds.Contains(bagId) || cookId > 0) return false;
        bool compost = false;
        try { compost = CompostConfig.IsCompostBin(cfgId); } catch { }
        return !compost;
    }

    internal static List<IngredientCandidate> Collect(HashSet<long> exclude)
    {
        var table = new List<IngredientCandidate>();
        var im = IM();
        if (im == null) return table;
        foreach (var owner in StorageOwners())
        {
            Il2CppSystem.Collections.Generic.List<ItemData> items = null;
            try { items = im.GetItemDataList(owner); } catch { }
            if (items == null) continue;
            for (int i = 0; i < items.Count; i++)
            {
                if (!TryRead(items, i, out var c)) continue;
                if (exclude == null || !exclude.Contains(c.Id)) table.Add(c);
            }
        }
        return table;
    }

    private static bool TryRead(Il2CppSystem.Collections.Generic.List<ItemData> items, int index, out IngredientCandidate c)
    {
        c = default;
        try
        {
            var item = items[index];
            if (item == null) return false;
            c.ConfigId = item.ItemConfigId;
            var meta = Meta(c.ConfigId);
            if (!meta.Cookable || item.Locked) return false;
            c.Id = item.InstanceId;
            c.Count = item.ItemCount;
            c.TimeLeft = item.TimeLeft;
            if (item.OriginalTimeLeft > 0 && c.TimeLeft <= 0) return false;
            c.SubCategory = meta.SubCategory;
            c.Tier = meta.Tier;
            return true;
        }
        catch { return false; }
    }

    private static ItemMeta Meta(int configId)
    {
        if (ItemMetas.TryGetValue(configId, out var meta)) return meta;
        Config_Item cfg = null;
        try { cfg = CM()?.Get_Config_Item(configId); } catch { }
        if (cfg == null) return NotCookable;
        meta = NotCookable;
        try
        {
            if (cfg.Category == 1 && cfg.CanCook && cfg.CutProductId <= 0)
                meta = new ItemMeta
                {
                    Cookable = true,
                    SubCategory = cfg.SubCategory,
                    Tier = (int)CookingTierResolver.ResolveIngredientTier(cfg),
                };
        }
        catch { return NotCookable; }
        ItemMetas[configId] = meta;
        return meta;
    }
}
