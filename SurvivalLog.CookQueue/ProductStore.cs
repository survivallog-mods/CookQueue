using System;
using System.Collections.Generic;
using System.Linq;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;

namespace SurvivalLog.CookQueue;

internal static class ProductStore
{
    private const string Tagged = "标签柜";
    private const string Fridge = "冰箱";
    private const string Bag = "背包";
    private const string Ground = "丢地";

    private sealed class Box
    {
        public Furniture F;
        public FurnitureTagComponent Tag;
    }

    internal static string Store(Furniture f, List<ItemData> items)
    {
        if (IngredientPool.IM() == null) return null;
        long from = f.InstanceId;
        var tagged = new List<Box>();
        var fridges = new List<Box>();
        var list = IngredientPool.AM()?.GetFurnituresWithBag(0, true, true, false);
        if (list != null)
            for (int i = 0; i < list.Count; i++)
            {
                var furn = list[i];
                if (furn == null || furn.InstanceId == from || !ItemManager.IsQuickStoreContainer(furn) || StoveOps.Comp(furn) != null) continue;
                var tag = AgentTools.GetAgentComponent<FurnitureTagComponent>(furn);
                var box = new Box { F = furn, Tag = tag != null && !tag.IsRuleEmpty() ? tag : null };
                if (box.Tag != null) tagged.Add(box);
                var cfg = IngredientPool.CM()?.Get_Config_Furniture(furn.AgentConfigId);
                if (cfg != null && ItemManager.IsFridgeConfig(cfg)) fridges.Add(box);
            }
        float hours = StoveOps.NowHours();
        var count = new Dictionary<string, int>();
        foreach (var item in items)
        {
            string where = PutTagged(item, from, tagged, hours, out var tried) ?? PutFridge(item, from, fridges, tried);
            if (where != null) Put(count, where, 1);
        }
        var left = StoveOps.Bench(f);
        if (left.Count != 0)
        {
            Put(count, Bag, StoveOps.ReturnToBag(f, left));
            Put(count, Ground, StoveOps.Drop(f, StoveOps.Bench(f)));
        }
        f.RefreshPendingProductAfterWorkbenchChange();
        return string.Join("、", count.Select(kv => kv.Key + " " + kv.Value + " 件"));
    }

    private static string PutTagged(ItemData item, long from, List<Box> tagged, float hours, out HashSet<long> tried)
    {
        tried = new HashSet<long>();
        var cfg = IngredientPool.CM()?.Get_Config_Item(item.ItemConfigId);
        if (cfg == null) return null;
        float days = ItemManager.GetRemainingShelfDays(cfg, item, hours);
        var hits = new List<(Box Box, int Level, int Rank)>();
        foreach (var box in tagged)
            if (box.Tag.TryGetPutRank(box.F.AgentConfigId, cfg, days, out var level, out var rank))
                hits.Add((box, level, rank));
        hits.Sort(ByRank);
        foreach (var hit in hits)
        {
            long to = hit.Box.F.InstanceId;
            tried.Add(to);
            if (StoveOps.Move(item.InstanceId, from, to)) return Tagged;
        }
        return null;
    }

    private static string PutFridge(ItemData item, long from, List<Box> fridges, HashSet<long> tried)
    {
        foreach (var box in fridges)
        {
            long to = box.F.InstanceId;
            if (tried.Contains(to)) continue;
            tried.Add(to);
            if (StoveOps.Move(item.InstanceId, from, to)) return Fridge;
        }
        return null;
    }

    private static int ByRank((Box Box, int Level, int Rank) a, (Box Box, int Level, int Rank) b) =>
        a.Level != b.Level ? a.Level.CompareTo(b.Level)
        : a.Rank != b.Rank ? b.Rank.CompareTo(a.Rank)
        : a.Box.F.InstanceId.CompareTo(b.Box.F.InstanceId);

    private static void Put(Dictionary<string, int> count, string where, int n)
    {
        if (n > 0) count[where] = count.GetValueOrDefault(where) + n;
    }
}
