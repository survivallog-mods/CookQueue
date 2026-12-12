using System;
using System.Collections.Generic;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;

namespace SurvivalLog.CookQueue;

internal struct IngredientCandidate
{
    public long Id;
    public int ConfigId;
    public int SubCategory;
    public int Tier;
    public int TimeLeft;
    public int Count;
    public int UseTimes;
    public bool Cookable;
    public bool Locked;
}

internal static class IngredientPool
{
    private static readonly Dictionary<int, ItemMeta> ItemMetas = new();
    private static readonly ItemMeta NotCookable = new();
    private static List<long> _tabOwners = new();
    private static Il2CppSystem.Type _cookingUiType;
    private static string _warned;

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
        long bagOwner = 0;
        try { bagOwner = ActionDispatcher.GetLeadingRoleAgentId(); } catch { }
        if (UiOpen()) ReadTabs();
        var owners = new List<long>();
        if (bagOwner != 0) owners.Add(bagOwner);
        var tabs = _tabOwners;
        for (int i = 0; i < tabs.Count; i++)
            if (tabs[i] != bagOwner) owners.Add(tabs[i]);
        return owners;
    }

    internal static void ClearTabs() => _tabOwners = new List<long>();

    private static bool UiOpen()
    {
        if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return false;
        try
        {
            _cookingUiType ??= Il2CppInterop.Runtime.Il2CppType.From(typeof(WebUI_Cooking));
            return BaseSingleton<ReduxUISystem>.Instance.IsUIActive(_cookingUiType);
        }
        catch (Exception e)
        {
            Warn("取料池读界面状态异常: " + e.Message);
            return false;
        }
    }

    private static void ReadTabs()
    {
        try
        {
            var fresh = new List<long>();
            var tabs = BaseSingleton<ReduxUISystem>.Instance.GetStateByUI(_cookingUiType)?.TryCast<State_Web_Cooking>()?.BagTabs;
            if (tabs != null)
                for (int i = 0; i < tabs.Count; i++)
                {
                    var tab = tabs[i];
                    if (tab == null || tab.Locked.Value) continue;
                    long owner = tab.OwnerId.Value;
                    if (owner != 0 && !fresh.Contains(owner)) fresh.Add(owner);
                }
            if (fresh.Count > 0) _tabOwners = fresh;
        }
        catch (Exception e)
        {
            Warn("取料池读页签异常: " + e.Message);
        }
    }

    private static void Warn(string text)
    {
        if (_warned == text) return;
        _warned = text;
        CookQueuePlugin.Log.LogWarning("[CookQueue.Pool] " + text);
    }

    internal static List<IngredientCandidate> Collect()
    {
        var table = new List<IngredientCandidate>();
        var im = IM();
        if (im == null) return table;
        foreach (var owner in StorageOwners()) Append(table, im, owner);
        return table;
    }

    internal static List<IngredientCandidate> Collect(long owner)
    {
        var table = new List<IngredientCandidate>();
        var im = IM();
        if (im != null) Append(table, im, owner);
        return table;
    }

    private static void Append(List<IngredientCandidate> table, ItemManager im, long owner)
    {
        Il2CppSystem.Collections.Generic.List<ItemData> items = null;
        try { items = im.GetItemDataList(owner); } catch { }
        if (items == null) return;
        for (int i = 0; i < items.Count; i++)
            if (TryRead(items, i, out var c)) table.Add(c);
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
            c.Cookable = meta.Cookable;
            c.SubCategory = meta.SubCategory;
            if (!c.Cookable) return true;
            c.Locked = item.Locked;
            if (c.Locked) return true;
            c.Id = item.InstanceId;
            c.Count = item.ItemCount;
            c.TimeLeft = item.TimeLeft;
            c.UseTimes = item.UseTimes;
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
        try
        {
            meta = new ItemMeta
            {
                Cookable = cfg.Category == 1 && cfg.CanCook && cfg.CutProductId <= 0,
                SubCategory = cfg.SubCategory,
            };
            if (meta.Cookable) meta.Tier = (int)CookingTierResolver.ResolveIngredientTier(cfg);
        }
        catch { return NotCookable; }
        ItemMetas[configId] = meta;
        return meta;
    }
}
