using System;
using System.Collections.Generic;
using System.Linq;
using GameCore.HotUpdate;

namespace SurvivalLog.CookQueue;

public enum PickFail
{
    None = 0,
    Shortage,
    BigStack,
}

internal static class IngredientPicker
{
    private const string TagMissingText = "符合标签的食材";
    internal const int DarkDishId = 100;

    public static bool StoveAllows(int recipeId, Config_FurnitureCook cookCfg)
    {
        var allowed = cookCfg?.AllowedRecipes;
        if (recipeId == DarkDishId || allowed == null) return false;
        for (int i = 0; i < allowed.Count; i++)
            if (allowed[i] == recipeId)
                return NeedCount(recipeId) <= cookCfg.MaxFoodCount;
        return false;
    }

    public static int NeedCount(int recipeId) => NeedCount(RecipeCfg(recipeId));

    public static int[] AllowedRecipes(Config_FurnitureCook cookCfg)
    {
        var ids = new List<int>();
        var allowed = cookCfg?.AllowedRecipes;
        var dict = IngredientPool.CM()?._Config_CookingRecipe_Dict;
        if (allowed == null || dict == null) return ids.ToArray();
        var whitelist = new HashSet<int>();
        for (int i = 0; i < allowed.Count; i++) whitelist.Add(allowed[i]);
        foreach (var kv in dict)
        {
            if (kv.Key == DarkDishId || kv.Value == null || !whitelist.Contains(kv.Key)) continue;
            if (NeedCount(kv.Value) <= cookCfg.MaxFoodCount) ids.Add(kv.Key);
        }
        ids.Sort();
        return ids.ToArray();
    }

    public static List<List<long>> Pick(int recipeId, int portions, IDictionary<long, int> claimed, out PickFail fail, out string missingText)
    {
        var recipe = RecipeCfg(recipeId);
        var specific = CopyIds(recipe?.SpecificItems);
        var tags = CopyIds(recipe?.TagCombo);
        if (specific.Count + tags.Count == 0)
        {
            fail = PickFail.Shortage;
            missingText = "";
            return new List<List<long>>();
        }
        return Group(IngredientPool.Collect(), specific, tags, recipe.Tier, portions, claimed, ConfigName, TagName, out fail, out missingText);
    }

    internal static int[] Queueable(IEnumerable<int> recipes, IDictionary<long, int> claimed)
    {
        var table = IngredientPool.Collect();
        var ok = new List<int>();
        foreach (var recipeId in recipes)
        {
            var recipe = RecipeCfg(recipeId);
            if (recipe == null) continue;
            if (Group(table, CopyIds(recipe.SpecificItems), CopyIds(recipe.TagCombo), recipe.Tier, 1, claimed, ConfigName, TagName, out _, out _).Count > 0)
                ok.Add(recipeId);
        }
        return ok.ToArray();
    }

    public static List<long> CollectOwners() => IngredientPool.StorageOwners();

    public static string ItemName(long instanceId)
    {
        try
        {
            var item = IngredientPool.IM()?.GetItemData(instanceId);
            return item == null ? null : ConfigName(item.ItemConfigId);
        }
        catch { return null; }
    }

    internal static List<List<long>> Group(
        List<IngredientCandidate> table,
        List<int> specific,
        List<int> tags,
        int recipeTier,
        int portions,
        IDictionary<long, int> claimed,
        Func<int, string> configName,
        Func<int, string> tagName,
        out PickFail fail,
        out string missingText)
    {
        var groups = new List<List<long>>(portions);
        var free = new Dictionary<long, int>();
        foreach (var c in table)
        {
            if (!Admitted(c)) continue;
            free[c.Id] = Math.Max(1, c.UseTimes) - (claimed != null && claimed.TryGetValue(c.Id, out var n) ? n : 0);
        }
        var taken = new HashSet<long>();
        var missing = new List<int>();
        var missingTags = new List<int>();
        bool bigStack = false;
        for (int p = 0; p < portions; p++)
        {
            taken.Clear();
            var group = new List<long>(specific.Count + tags.Count);
            for (int i = 0; i < specific.Count; i++)
            {
                if (Take(table, free, taken, specific[i], false, recipeTier, group)) continue;
                if (!missing.Contains(specific[i])) missing.Add(specific[i]);
                bigStack |= HasStack(table, specific[i], false, recipeTier);
            }
            for (int i = 0; i < tags.Count; i++)
            {
                if (Take(table, free, taken, tags[i], true, recipeTier, group)) continue;
                if (!missingTags.Contains(tags[i])) missingTags.Add(tags[i]);
                bigStack |= HasStack(table, tags[i], true, recipeTier);
            }
            groups.Add(group);
        }
        missingText = MissingText(missing, missingTags, configName, tagName);
        if (missing.Count == 0 && missingTags.Count == 0)
        {
            fail = PickFail.None;
            return groups;
        }
        fail = bigStack ? PickFail.BigStack : PickFail.Shortage;
        return new List<List<long>>();
    }

    private static bool Take(List<IngredientCandidate> table, Dictionary<long, int> free, HashSet<long> taken, int key, bool byTag, int recipeTier, List<long> group)
    {
        int best = -1;
        for (int i = 0; i < table.Count; i++)
        {
            var c = table[i];
            if (!Admitted(c) || c.Count != 1 || free[c.Id] <= 0 || taken.Contains(c.Id) || !Matches(c, key, byTag, recipeTier)) continue;
            if (best < 0 || RanksBefore(c, table[best], byTag, recipeTier)) best = i;
        }
        if (best < 0) return false;
        free[table[best].Id]--;
        taken.Add(table[best].Id);
        group.Add(table[best].Id);
        return true;
    }

    private static bool HasStack(List<IngredientCandidate> table, int key, bool byTag, int recipeTier)
    {
        for (int i = 0; i < table.Count; i++)
            if (Admitted(table[i]) && table[i].Count > 1 && Matches(table[i], key, byTag, recipeTier)) return true;
        return false;
    }

    private static bool Admitted(IngredientCandidate c) => c.Cookable && !c.Locked;

    internal static string Explain(int recipeId, IDictionary<long, int> claimed, long stoveId)
    {
        var recipe = RecipeCfg(recipeId);
        var tier = recipe?.Tier ?? 0;
        var table = IngredientPool.Collect();
        var bench = IngredientPool.Collect(stoveId);
        var used = new HashSet<long>();
        var parts = new List<string>();
        var specific = CopyIds(recipe?.SpecificItems);
        var tags = CopyIds(recipe?.TagCombo);
        for (int i = 0; i < specific.Count; i++)
        {
            var why = Rule(table, used, specific[i], false, tier, claimed, ConfigName(specific[i]) ?? "食材" + specific[i]);
            if (why != null) parts.Add(OnBench(bench, specific[i], false, why));
        }
        for (int i = 0; i < tags.Count; i++)
        {
            var why = Rule(table, used, tags[i], true, tier, claimed, TagName(tags[i]) + "(" + tags[i] + ")");
            if (why != null) parts.Add(OnBench(bench, tags[i], true, why));
        }
        return string.Join("；", parts);
    }

    private static string OnBench(List<IngredientCandidate> bench, int key, bool byTag, string why)
    {
        int n = 0;
        for (int i = 0; i < bench.Count; i++)
            if (bench[i].Cookable && (byTag ? bench[i].SubCategory == key : bench[i].ConfigId == key)) n++;
        return n > 0 ? why + "（灶台台面上有 " + n + " 件）" : why;
    }

    private static string Rule(List<IngredientCandidate> table, HashSet<long> used, int key, bool byTag, int recipeTier, IDictionary<long, int> claimed, string name)
    {
        int occupied = 0, locked = 0, uncookable = 0, stack = 0, tier = 0, total = 0;
        bool usable = false;
        for (int i = 0; i < table.Count; i++)
        {
            var c = table[i];
            if (byTag ? c.SubCategory != key : c.ConfigId != key) continue;
            total++;
            if (!c.Cookable) { uncookable++; continue; }
            if (c.Locked) { locked++; continue; }
            if (byTag && !TierOk(c.Tier, recipeTier)) { tier++; continue; }
            if (c.Count != 1) { stack++; continue; }
            int free = Math.Max(1, c.UseTimes) - (claimed != null && claimed.TryGetValue(c.Id, out var n) ? n : 0);
            if (free <= 0) { occupied++; continue; }
            if (!usable && !used.Contains(c.Id))
            {
                usable = true;
                used.Add(c.Id);
            }
        }
        if (usable) return null;
        if (total == 0) return name + "：取料池里没有";
        var parts = new List<string>();
        if (occupied > 0) parts.Add("已被队列占用 " + occupied + " 件");
        if (locked > 0) parts.Add("已锁定 " + locked + " 件");
        if (stack > 0) parts.Add("堆叠数不为 1 " + stack + " 件");
        if (tier > 0) parts.Add("档位不符 " + tier + " 件");
        if (uncookable > 0) parts.Add("配置上不可烹饪 " + uncookable + " 件");
        return name + "：" + (parts.Count == 0 ? "可用的数量不够这份菜的需求" : string.Join("、", parts));
    }

    private static bool Matches(IngredientCandidate c, int key, bool byTag, int recipeTier) =>
        byTag ? c.SubCategory == key && TierOk(c.Tier, recipeTier) : c.ConfigId == key;

    private static bool TierOk(int tier, int recipeTier) => recipeTier == 0 || tier == 0 || tier >= recipeTier;

    private static bool RanksBefore(IngredientCandidate a, IngredientCandidate b, bool byTag, int recipeTier)
    {
        if (byTag && recipeTier != 0 && a.Tier != b.Tier) return a.Tier < b.Tier;
        if ((a.TimeLeft > 0) != (b.TimeLeft > 0)) return a.TimeLeft > 0;
        return a.TimeLeft > 0 && a.TimeLeft < b.TimeLeft;
    }

    private static string MissingText(List<int> missing, List<int> missingTags, Func<int, string> configName, Func<int, string> tagName)
    {
        var parts = new List<string>();
        foreach (var configId in missing)
        {
            var name = configName(configId);
            if (!string.IsNullOrEmpty(name)) parts.Add(name);
        }
        foreach (var sub in missingTags) parts.Add(tagName(sub));
        return string.Join("、", parts);
    }

    private static Config_CookingRecipe RecipeCfg(int recipeId) =>
        IngredientPool.CM()?.Get_Config_CookingRecipe(recipeId);

    private static int NeedCount(Config_CookingRecipe recipe) =>
        Count(recipe?.SpecificItems) + Count(recipe?.TagCombo);

    private static int Count(Il2CppSystem.Collections.Generic.List<int> ids) => ids?.Count ?? 0;

    private static List<int> CopyIds(Il2CppSystem.Collections.Generic.List<int> ids)
    {
        var copy = new List<int>();
        if (ids == null) return copy;
        for (int i = 0; i < ids.Count; i++) copy.Add(ids[i]);
        return copy;
    }

    private static string ConfigName(int configId)
    {
        Config_Item cfg = null;
        try { cfg = IngredientPool.CM()?.Get_Config_Item(configId); } catch { }
        if (cfg == null) return null;
        var name = cfg.ItemName_Local;
        return string.IsNullOrEmpty(name) ? cfg.ItemName : name;
    }

    private static string TagName(int subCategory)
    {
        Config_ItemSubCategory cfg = null;
        try { cfg = IngredientPool.CM()?.Get_Config_ItemSubCategory(subCategory); } catch { }
        return cfg == null || string.IsNullOrEmpty(cfg.Name_Local) ? TagMissingText : cfg.Name_Local;
    }
}
