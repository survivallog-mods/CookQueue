using System;
using System.Collections.Generic;
using System.Text;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;
using UnityEngine;

namespace SurvivalLog.CookQueue;

internal static class SelfTestHarness
{
    private const long FakeStoveId = -1L;

    private static readonly Il2CppSystem.Type CookingUiType =
        Il2CppInterop.Runtime.Il2CppType.From(typeof(WebUI_Cooking));

    private static readonly Dictionary<long, string> FakeItemNames = new()
    {
        [900001] = "鱼",
        [900002] = "盐",
        [900003] = "\"郫县\"豆瓣\\酱",
        [900005] = "花椒",
        [900006] = "肉",
    };

    private static float _nextTick;
    private static bool _fired;

    internal static void Tick()
    {
        if (CookQueuePlugin.CfgSelfTest.Value == 0 || _fired) return;
        if (Time.unscaledTime < _nextTick) return;
        _nextTick = Time.unscaledTime + 0.5f;
        if (!CookingUiActive()) return;
        _fired = true;
        LogSnapshot();
    }

    private static bool CookingUiActive()
    {
        try
        {
            return BaseSingleton<ReduxUISystem>.IsInstanceCreated
                && BaseSingleton<ReduxUISystem>.Instance.IsUIActive(CookingUiType);
        }
        catch { return false; }
    }

    private static void LogSnapshot()
    {
        var stove = QueueState.Stove(FakeStoveId);
        stove.PauseReason = "手动停止";
        stove.Done = 7;
        stove.Allowed = new[] { 7101, 7102, 7199 };
        QueueState.Add(stove, new CookTask
        {
            RecipeId = 7101,
            DishName = "水煮\"鱼\"片",
            IconId = 7101,
            Left = 2,
            Total = 3,
            Status = TaskStatus.Cooking,
            ReserveGroups = { new List<long> { 900003, 900004 }, new List<long> { 900001, 900002 } },
        });
        QueueState.Add(stove, new CookTask
        {
            RecipeId = 7102,
            DishName = "鱼香肉丝\\家常",
            IconId = 7102,
            Left = 1,
            Total = 1,
            Status = TaskStatus.Queued,
            ReserveGroups = { new List<long> { 900005, 900006 } },
        });
        QueueState.Add(stove, new CookTask
        {
            RecipeId = 7199,
            DishName = "佛跳墙",
            IconId = 7199,
            Left = 1,
            Total = 2,
            Status = TaskStatus.Blocked,
            BlockedReason = "食材不足（缺：鱼）",
        });
        QueueState.SyncReservedIds();
        var view = new StoveView
        {
            Heat = "fuel",
            HeatPct = 80,
            Phase = "cooking",
            Cooking = "水煮\"鱼\"片",
            Progress = 45,
            Supported = true,
        };
        var json = QueueState.SnapshotJson(FakeStoveId, view, FakeName);
        CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 快照: " + json);
        LogPicks();
        QueueState.Stoves.Remove(FakeStoveId);
        QueueState.SyncReservedIds();
    }

    private static void LogPicks()
    {
        int fixedId = 0, tagId = 0;
        try { FindRecipes(out fixedId, out tagId); }
        catch (Exception e) { Warn("找菜谱", e); }
        if (fixedId != 0) LogPick(fixedId);
        if (tagId != 0) LogPick(tagId);
        try
        {
            var owners = IngredientPicker.CollectOwners();
            var sb = new StringBuilder("[CookQueue.SelfTest] 取料池 ").Append(owners.Count).Append(" 个容器");
            foreach (var owner in owners) sb.Append(" 0x").Append(owner.ToString("X"));
            CookQueuePlugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Warn("取料池", e); }
    }

    private static void FindRecipes(out int fixedId, out int tagId)
    {
        fixedId = 0;
        tagId = 0;
        foreach (var kv in BaseSingleton<ConfigManager>.Instance._Config_CookingRecipe_Dict)
        {
            var recipe = kv.Value;
            if (recipe == null) continue;
            bool hasFixed = recipe.SpecificItems != null && recipe.SpecificItems.Count > 0;
            bool hasTag = recipe.TagCombo != null && recipe.TagCombo.Count > 0;
            if (hasFixed && (fixedId == 0 || kv.Key < fixedId)) fixedId = kv.Key;
            if (hasTag && (tagId == 0 || kv.Key < tagId)) tagId = kv.Key;
        }
    }

    private static void LogPick(int recipeId)
    {
        try
        {
            var cm = BaseSingleton<ConfigManager>.Instance;
            var groups = IngredientPicker.Pick(recipeId, 2, new HashSet<long>(), out var fail, out var missingText);
            var sb = new StringBuilder("[CookQueue.SelfTest] 选料 ")
                .Append(cm.Get_Config_CookingRecipe(recipeId).RecipeName_Local)
                .Append('(').Append(recipeId).Append(")：");
            if (fail != PickFail.None)
            {
                sb.Append("失败 ").Append(fail).Append("，缺：").Append(missingText);
            }
            else
            {
                for (int g = 0; g < groups.Count; g++)
                {
                    sb.Append(g == 0 ? "第" : "；第").Append(g + 1).Append("份 ");
                    for (int i = 0; i < groups[g].Count; i++)
                    {
                        if (i > 0) sb.Append('、');
                        AppendPicked(sb, groups[g][i]);
                    }
                }
            }
            CookQueuePlugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Warn("选料 " + recipeId, e); }
    }

    private static void AppendPicked(StringBuilder sb, long instanceId)
    {
        var item = BaseSingleton<BattleLogicWorld>.Instance._ItemManager.GetItemData(instanceId);
        var cfg = item == null ? null : BaseSingleton<ConfigManager>.Instance.Get_Config_Item(item.ItemConfigId);
        sb.Append(IngredientPicker.ItemName(instanceId))
          .Append("[owner=0x").Append((item?.OwnerId ?? 0).ToString("X"))
          .Append(" TimeLeft=").Append(item?.TimeLeft ?? 0)
          .Append(" 档位=").Append(cfg == null ? 0 : (int)CookingTierResolver.ResolveIngredientTier(cfg))
          .Append(']');
    }

    private static void Warn(string step, Exception e) =>
        CookQueuePlugin.Log.LogWarning("[CookQueue.SelfTest] " + step + " 点检异常: " + e.Message);

    private static string FakeName(long instanceId) =>
        FakeItemNames.TryGetValue(instanceId, out var name) ? name : null;
}
