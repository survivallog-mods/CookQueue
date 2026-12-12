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
    private const int DarkDishId = 100;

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
    private static long _followStoveId;
    private static float _followStartAt;

    internal static void Tick()
    {
        if (CookQueuePlugin.CfgSelfTest.Value == 0 || (_fired && _followStoveId == 0)) return;
        if (Time.unscaledTime < _nextTick) return;
        _nextTick = Time.unscaledTime + 0.5f;
        if (!_fired)
        {
            if (!CookingUiActive()) return;
            _fired = true;
            LogSnapshot();
        }
        else FollowUp();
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
        int firstId = 0, tagId = 0;
        bool specified = false;
        try { specified = FindRecipes(out firstId, out tagId); }
        catch (Exception e) { Warn("找菜谱", e); }
        if (firstId != 0)
        {
            LogRecipeChoice(firstId, specified);
            LogPick(firstId);
        }
        if (tagId != 0) LogPick(tagId);
        try
        {
            var owners = IngredientPicker.CollectOwners();
            var sb = new StringBuilder("[CookQueue.SelfTest] 取料池 ").Append(owners.Count).Append(" 个容器");
            foreach (var owner in owners) sb.Append(" 0x").Append(owner.ToString("X"));
            CookQueuePlugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Warn("取料池", e); }
        if (firstId != 0)
            try { LogStove(firstId); }
            catch (Exception e) { Warn("灶台", e); }
        if (firstId != 0)
            try { EnqueueSelfTest(firstId); }
            catch (Exception e) { Warn("队列入队", e); }
    }

    private static void EnqueueSelfTest(int recipeId)
    {
        long stoveId = CurrentStoveId();
        if (stoveId == 0)
        {
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 队列 入队：取不到当前灶台，跳过");
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            bool ok = StoveRunner.Enqueue(stoveId, recipeId, out var msg);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 队列 入队：" + msg);
            if (!ok) break;
        }
    }

    private static void LogStove(int recipeId)
    {
        long stoveId = CurrentStoveId();
        var stove = StoveOps.FindStove(stoveId);
        var comp = stove == null ? null : StoveOps.Comp(stove);
        if (comp == null || comp.State != CookingState.Idle || StoveOps.Bench(stove).Count != 0)
        {
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台当前不空闲或台面不空，跳过开火点检");
            return;
        }
        var cfg = StoveOps.CookCfg(comp);
        if (cfg == null || cfg.CookMode != 0)
        {
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台不是普通模式（CookMode="
                + (cfg == null ? -1 : cfg.CookMode) + "），跳过开火点检");
            return;
        }
        var groups = IngredientPicker.Pick(recipeId, 1, new Dictionary<long, int>(), out var fail, out var missingText);
        if (fail != PickFail.None)
        {
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 选料失败 " + fail + "，缺：" + missingText + "，跳过开火点检");
            return;
        }
        var ids = groups[0];
        var names = new string[ids.Count];
        for (int i = 0; i < ids.Count; i++) names[i] = StoveItemText(ids[i]);
        var origOwner = new Dictionary<long, long>();
        var benchIds = new List<long>();
        try
        {
            bool moved = StoveOps.MoveToBench(stoveId, ids, origOwner, out benchIds);
            var sb = new StringBuilder("[CookQueue.SelfTest] 灶台 搬上台面：").Append(moved)
                .Append("（").Append(ids.Count).Append(" 件：");
            for (int i = 0; i < names.Length; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(names[i]);
            }
            sb.Append("），台面实例 ");
            for (int i = 0; i < benchIds.Count; i++)
            {
                if (i > 0) sb.Append('、');
                sb.Append(names[i]).Append("=0x").Append(benchIds[i].ToString("X"));
            }
            CookQueuePlugin.Log.LogInfo(sb.ToString());
            LogSplit(ids, benchIds, names);
            if (!moved)
            {
                Abort(stove, benchIds, origOwner);
                return;
            }
            bool valid = StoveOps.Validate(stove, recipeId, cfg);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 校验菜谱 " + recipeId + "：" + valid);
            if (!valid)
            {
                Abort(stove, benchIds, origOwner);
                return;
            }
            float duration = StoveOps.CookDuration(recipeId, cfg);
            bool started = StoveOps.Start(stove, recipeId, duration, out _);
            var after = StoveOps.Comp(stove);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 开火 " + recipeId + "：" + started
                + "，State=" + after.State + "，MatchedRecipeId=" + after.MatchedRecipeId + "，CookDuration=" + duration);
            if (!started)
            {
                Abort(stove, benchIds, origOwner);
                return;
            }
            _followStoveId = stoveId;
            _followStartAt = Time.unscaledTime;
            var world = BaseSingleton<BattleLogicWorld>.Instance;
            if (world.IsPause)
            {
                world.OnResume();
                CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 世界原本是暂停的，已恢复");
            }
        }
        catch (Exception e)
        {
            Warn("灶台开火点检", e);
            if (_followStoveId != stoveId) Abort(stove, benchIds, origOwner);
        }
    }

    private static void LogSplit(List<long> ids, List<long> benchIds, string[] names)
    {
        var parts = new StringBuilder();
        int n = 0;
        for (int i = 0; i < benchIds.Count; i++)
        {
            if (ids[i] == benchIds[i]) continue;
            if (n++ > 0) parts.Append('；');
            var src = BaseSingleton<BattleLogicWorld>.Instance._ItemManager.GetItemData(ids[i]);
            parts.Append(names[i]).Append(" 记账 0x").Append(ids[i].ToString("X"))
                .Append("（搬后剩 ").Append(src?.UseTimes ?? 0).Append(" 次）→ 台面 0x").Append(benchIds[i].ToString("X"));
        }
        if (n == 0) return;
        CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 官方预拆分 " + n + " 件：" + parts
            + "（记账的那件留在原处，上台面的是拆出来的新实例）");
    }

    private static void Abort(Furniture stove, List<long> ids, Dictionary<long, long> origOwner)
    {
        var comp = StoveOps.Comp(stove);
        if (comp != null && (comp.MatchedRecipeId == DarkDishId || comp.State != CookingState.Idle))
        {
            StoveOps.Stop(stove);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 已停火：State=" + comp.State
                + "，MatchedRecipeId=" + comp.MatchedRecipeId);
        }
        bool back = StoveOps.MoveBack(stove.InstanceId, ids, origOwner);
        var left = StoveOps.Bench(stove);
        int toBag = StoveOps.ReturnToBag(stove, left);
        CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 已退回食材：MoveBack=" + back
            + "，退回背包 " + toBag + "/" + left.Count + " 件，台面剩余 " + StoveOps.Bench(stove).Count + " 件");
    }

    private static void FollowUp()
    {
        long stoveId = _followStoveId;
        _followStoveId = 0;
        try
        {
            var stove = StoveOps.FindStove(stoveId);
            var comp = stove == null ? null : StoveOps.Comp(stove);
            if (comp == null)
            {
                CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 跟进中断：灶台找不到了");
                return;
            }
            float elapsed = Time.unscaledTime - _followStartAt;
            bool pending = comp.HasPendingProduct;
            if (!pending && elapsed < 300f)
            {
                _followStoveId = stoveId;
                return;
            }
            if (!pending)
            {
                CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 超过 300 秒仍未出锅（用时 " + elapsed.ToString("F1")
                    + " 秒，State=" + comp.State + "）：没有待领成品，不领取");
                return;
            }
            bool can = StoveOps.CanCollect(stove);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 出锅（用时 " + elapsed.ToString("F1")
                + " 秒，State=" + comp.State + "）：CanCollect=" + can);
            if (!can) return;
            StoveOps.Collect(stove);
            CookQueuePlugin.Log.LogInfo("[CookQueue.SelfTest] 灶台 已领取，台面剩余 " + StoveOps.Bench(stove).Count + " 件");
        }
        catch (Exception e) { Warn("灶台跟进", e); }
    }

    private static long CurrentStoveId()
    {
        try
        {
            if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return 0;
            var state = BaseSingleton<ReduxUISystem>.Instance.GetStateByUI(CookingUiType)?.TryCast<State_Web_Cooking>();
            return state?.CurrentFurnitureId ?? 0;
        }
        catch { return 0; }
    }

    private static string StoveItemText(long instanceId)
    {
        var item = BaseSingleton<BattleLogicWorld>.Instance._ItemManager.GetItemData(instanceId);
        var name = IngredientPicker.ItemName(instanceId);
        return item != null && item.UseTimes > 1 ? name + "(可用 " + item.UseTimes + " 次)" : name;
    }

    private static bool FindRecipes(out int firstId, out int tagId)
    {
        var dict = BaseSingleton<ConfigManager>.Instance._Config_CookingRecipe_Dict;
        int specifiedId = CookQueuePlugin.CfgSelfTest.Value;
        bool specified = dict.TryGetValue(specifiedId, out _);
        firstId = specified ? specifiedId : 0;
        tagId = 0;
        foreach (var kv in dict)
        {
            var recipe = kv.Value;
            if (recipe == null) continue;
            bool hasFixed = recipe.SpecificItems != null && recipe.SpecificItems.Count > 0;
            bool hasTag = recipe.TagCombo != null && recipe.TagCombo.Count > 0;
            if (!specified && hasFixed && (firstId == 0 || kv.Key < firstId)) firstId = kv.Key;
            if (hasTag && (tagId == 0 || kv.Key < tagId)) tagId = kv.Key;
        }
        return specified;
    }

    private static void LogRecipeChoice(int recipeId, bool specified)
    {
        try
        {
            var name = BaseSingleton<ConfigManager>.Instance.Get_Config_CookingRecipe(recipeId)?.RecipeName_Local;
            var sb = new StringBuilder("[CookQueue.SelfTest] 点检菜谱 ").Append(name).Append('(').Append(recipeId).Append(")：");
            if (specified)
                sb.Append("按 SelfTestRecipe 指定");
            else
                sb.Append("非有效菜谱 id（SelfTestRecipe=").Append(CookQueuePlugin.CfgSelfTest.Value).Append("），退回 id 最小的固定菜谱");
            CookQueuePlugin.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { Warn("点检菜谱", e); }
    }

    private static void LogPick(int recipeId)
    {
        try
        {
            var cm = BaseSingleton<ConfigManager>.Instance;
            var groups = IngredientPicker.Pick(recipeId, 2, new Dictionary<long, int>(), out var fail, out var missingText);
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
