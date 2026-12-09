using System;
using System.Collections.Generic;
using System.Linq;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;
using UnityEngine;

namespace SurvivalLog.CookQueue;

internal static class StoveRunner
{
    private const string PauseFuel = "燃料不足";
    private const string PausePower = "停电";
    private const string PauseBag = "背包已满";
    private const string PauseBench = "台面有物品";
    private const string PauseManual = "手动停止";
    private const string BlockGone = "灶台已拆除";
    private const string BlockShortage = "食材不足";
    private const string BlockMove = "食材搬不上台面";
    private const string BlockReject = "灶台不认这组食材";
    private const string BlockDark = "灶台把这道菜判成了黑暗料理";
    private const string BlockStart = "灶台拒绝开火";
    private const string BlockInterrupted = "烹饪被打断：食材被取走";

    private sealed class Active
    {
        public CookTask Task;
        public List<long> BenchIds = new();
    }

    private static readonly Dictionary<long, Active> _active = new();
    private static readonly Dictionary<long, CookTask> _pending = new();
    private static readonly List<(long Id, Furniture F, CookingComponent C)> _idle = new();
    private static Il2CppSystem.Type _cookingUiType;
    private static BattleLogicWorld _world;
    private static float _nextPoll;
    private static float _detectAt;
    private static bool _uiOpen;
    private static long _uiStoveId;

    public static void FastPoll()
    {
        var world = World();
        if (world != null && !ReferenceEquals(world, _world)) Reset(world);
        if (world == null) return;
        if (Time.unscaledTime >= _detectAt)
        {
            try { DetectDone(); }
            catch (Exception e) { _detectAt = Time.unscaledTime + 0.5f; Warn("完成检测", e); }
        }
        if (Time.unscaledTime < _nextPoll) return;
        _nextPoll = Time.unscaledTime + 0.5f;
        try { Poll(); }
        catch (Exception e) { Warn("轮询", e); }
    }

    private static void Reset(BattleLogicWorld world)
    {
        if (_world != null && (QueueState.ReservedItemIds.Count > 0 || _active.Count > 0 || _pending.Count > 0))
            Info("世界重建：队列清空");
        _world = world;
        QueueState.ClearAll();
        _active.Clear();
        _pending.Clear();
    }

    private static void Poll()
    {
        WatchUi();
        foreach (var stove in QueueState.Stoves.Values)
        {
            if (stove.Tasks.Count == 0) continue;
            try { Tick(stove); }
            catch (Exception e) { Warn("灶台 " + Hex(stove.FurnitureId), e); }
        }
    }

    private static void WatchUi()
    {
        bool open = CookingUiOpen();
        if (open)
        {
            if (!_uiOpen && _active.Count > 0) ResumeWorld("界面打开且队列在制");
            _uiStoveId = CurrentStoveId();
        }
        else if (_uiOpen) Resume(_uiStoveId);
        _uiOpen = open;
    }

    private static void Tick(StoveQueue stove)
    {
        long id = stove.FurnitureId;
        if (_pending.ContainsKey(id)) { CollectPending(stove); return; }
        if (stove.PauseReason == PauseManual) return;
        Recover(stove);
        var f = StoveOps.FindStove(id);
        var comp = f == null ? null : StoveOps.Comp(f);
        var cfg = comp == null ? null : StoveOps.CookCfg(comp);
        if (cfg == null)
        {
            foreach (var t in stove.Tasks)
                if (t.Status != TaskStatus.Blocked || t.BlockedReason != BlockGone) Block(t, BlockGone);
            return;
        }
        if (_active.ContainsKey(id)) { SyncHeat(stove, comp, cfg); return; }
        if (comp.State != CookingState.Idle) return;
        if (StoveOps.Bench(f).Count != 0) { Pause(stove, PauseBench); return; }
        if (!StoveOps.HeatOk(comp, cfg, out var why)) { Pause(stove, why); return; }
        Lift(stove, PauseFuel);
        Lift(stove, PausePower);
        Lift(stove, PauseBench);
        var next = stove.Tasks.Find(x => x.Status == TaskStatus.Queued);
        if (next != null) Dispatch(f, stove, next, comp, cfg);
    }

    private static void CollectPending(StoveQueue stove)
    {
        long id = stove.FurnitureId;
        var t = _pending[id];
        var f = StoveOps.FindStove(id);
        if (f == null || StoveOps.Comp(f) == null)
        {
            _pending.Remove(id);
            Block(t, BlockGone);
            return;
        }
        if (!StoveOps.CanCollect(f)) { Pause(stove, PauseBag); return; }
        StoveOps.Collect(f);
        _pending.Remove(id);
        FinishPortion(stove, t);
        Lift(stove, PauseBag);
        Info("收尾 #" + t.TaskId + " " + t.DishName + (t.Left > 0 ? "：成品已领取，剩余 " + t.Left + " 份" : "：成品已领取，全部完成"));
    }

    private static void SyncHeat(StoveQueue stove, CookingComponent comp, Config_FurnitureCook cfg)
    {
        if (!StoveOps.HeatOk(comp, cfg, out var why)) { Pause(stove, why); return; }
        Lift(stove, PauseFuel);
        Lift(stove, PausePower);
    }

    private static void Recover(StoveQueue stove)
    {
        foreach (var t in stove.Tasks)
        {
            if (t.Status != TaskStatus.Blocked || NoRetry(t.BlockedReason)) continue;
            var groups = IngredientPicker.Pick(t.RecipeId, t.Left, Claimed(t), out _, out _);
            if (groups.Count == 0) continue;
            t.ReserveGroups.Clear();
            t.ReserveGroups.AddRange(groups);
            t.BlockedReason = "";
            t.Status = TaskStatus.Queued;
            QueueState.SyncReservedIds();
            Info("#" + t.TaskId + " " + t.DishName + " 挂起恢复：重新选料 " + groups.Count + " 份");
        }
    }

    private static bool NoRetry(string reason) =>
        reason == BlockGone || reason == BlockReject || reason == BlockDark || reason == BlockStart;

    private static void Dispatch(Furniture f, StoveQueue stove, CookTask t, CookingComponent comp, Config_FurnitureCook cfg)
    {
        long id = stove.FurnitureId;
        if (Lost(t.ReserveGroups[0]) && !Repick(t)) return;
        var owner = new Dictionary<long, long>();
        var reason = BlockMove;
        try
        {
            if (StoveOps.MoveToBench(id, t.ReserveGroups[0], owner, out var benchIds))
            {
                reason = BlockReject;
                if (StoveOps.Validate(f, t.RecipeId, cfg))
                {
                    reason = BlockStart;
                    if (StoveOps.Start(f, t.RecipeId, StoveOps.CookDuration(t.RecipeId, cfg), out var dark))
                    {
                        _active.Add(id, new Active { Task = t, BenchIds = benchIds });
                        t.Status = TaskStatus.Cooking;
                        Info("派发 #" + t.TaskId + " " + t.DishName + " 第 " + (t.Total - t.Left + 1) + "/" + t.Total
                            + " 份：上台面 " + Names(benchIds) + "（灶台 " + Hex(id) + "）");
                        if (_uiOpen) ResumeWorld("派发后界面开着");
                        return;
                    }
                    reason = dark ? BlockDark : BlockStart;
                }
            }
        }
        catch (Exception e) { Warn("派发 #" + t.TaskId + " " + t.DishName, e); }
        Undo(f, id, owner);
        if (reason == BlockStart && !StoveOps.HeatOk(comp, cfg, out var why)) Pause(stove, why);
        else Block(t, reason);
    }

    private static bool Repick(CookTask t)
    {
        var groups = IngredientPicker.Pick(t.RecipeId, t.Left, Claimed(t), out _, out var missing);
        if (groups.Count == 0)
        {
            Block(t, BlockShortage + Lack(missing));
            return false;
        }
        t.ReserveGroups.Clear();
        t.ReserveGroups.AddRange(groups);
        QueueState.SyncReservedIds();
        Info("#" + t.TaskId + " " + t.DishName + " 记账的食材不在了，重新选料 " + groups.Count + " 份");
        return true;
    }

    private static void Undo(Furniture f, long id, Dictionary<long, long> owner)
    {
        try
        {
            var comp = StoveOps.Comp(f);
            if (comp != null && comp.State != CookingState.Idle) StoveOps.Stop(f);
            StoveOps.MoveBack(id, owner.Keys, owner);
            var left = StoveOps.Bench(f);
            if (left.Count == 0) return;
            int ok = StoveOps.ReturnToBag(f, left);
            Info("派发失败回退：退回背包 " + ok + "/" + left.Count + " 件，台面剩余 " + StoveOps.Bench(f).Count + " 件");
        }
        catch (Exception e) { Warn("派发回退", e); }
    }

    private static void DetectDone()
    {
        _idle.Clear();
        if (_active.Count == 0) return;
        foreach (var kv in _active)
        {
            try
            {
                var f = StoveOps.FindStove(kv.Key);
                var comp = f == null ? null : StoveOps.Comp(f);
                if (comp == null || comp.State == CookingState.Idle) _idle.Add((kv.Key, f, comp));
            }
            catch (Exception e) { _detectAt = Time.unscaledTime + 0.5f; Warn("读灶台状态 " + Hex(kv.Key), e); }
        }
        for (int i = 0; i < _idle.Count; i++) OnIdle(_idle[i].Id, _idle[i].F, _idle[i].C);
    }

    private static void OnIdle(long furnitureId, Furniture f, CookingComponent comp)
    {
        var rec = _active[furnitureId];
        var t = rec.Task;
        var stove = QueueState.Find(furnitureId);
        _active.Remove(furnitureId);
        if (comp == null) { Block(t, BlockGone); return; }
        if (comp.HasPendingProduct)
        {
            _pending.Add(furnitureId, t);
            Info("出锅 #" + t.TaskId + " " + t.DishName + "：成品在台面，等领取");
            return;
        }
        var mine = OnBench(f, rec.BenchIds);
        int ok = StoveOps.ReturnToBag(f, mine);
        if (mine.Count != rec.BenchIds.Count)
        {
            Block(t, BlockInterrupted);
            Info("打断 #" + t.TaskId + "：台面剩 " + mine.Count + "/" + rec.BenchIds.Count + " 件，退回背包 " + ok + " 件");
            return;
        }
        Pause(stove, PauseManual);
        Pop("这一份已停止，食材退回背包");
        Info("手动停止 #" + t.TaskId + " " + t.DishName + "：食材退回背包 " + ok + " 件");
        FinishPortion(stove, t);
    }

    private static void FinishPortion(StoveQueue stove, CookTask t)
    {
        if (t.ReserveGroups.Count > 0) t.ReserveGroups.RemoveAt(0);
        t.Left--;
        stove.Done++;
        QueueState.SyncReservedIds();
        if (t.Left > 0)
        {
            t.Status = TaskStatus.Queued;
            return;
        }
        QueueState.Remove(stove.FurnitureId, t.TaskId);
    }

    public static bool Enqueue(long furnitureId, int recipeId, out string msg)
    {
        msg = "这个灶台做不了这道菜";
        var f = StoveOps.FindStove(furnitureId);
        var comp = f == null ? null : StoveOps.Comp(f);
        var cfg = comp == null ? null : StoveOps.CookCfg(comp);
        if (cfg == null || cfg.CookMode != 0 || !IngredientPicker.StoveAllows(recipeId, cfg)) return false;
        var groups = IngredientPicker.Pick(recipeId, 1, Claimed(null), out var fail, out var missing);
        if (groups.Count == 0)
        {
            msg = fail == PickFail.BigStack ? "有食材是整堆的，先拆堆再排队" : "食材不足，无法加入" + Lack(missing);
            return false;
        }
        var stove = QueueState.Stove(furnitureId);
        var t = stove.Tasks.Find(x => x.RecipeId == recipeId && x.Status == TaskStatus.Queued);
        if (t == null)
        {
            t = new CookTask { RecipeId = recipeId, DishName = DishName(recipeId), IconId = recipeId, Left = 1, Total = 1, Status = TaskStatus.Queued };
            QueueState.Add(stove, t);
        }
        else
        {
            t.Left++;
            t.Total++;
        }
        t.ReserveGroups.Add(groups[0]);
        QueueState.SyncReservedIds();
        msg = "已加入烹饪队列：" + t.DishName + "（食材已记账，还在原处）";
        Info("入队 #" + t.TaskId + " " + t.DishName + " ×" + t.Left + "（灶台 " + Hex(furnitureId) + "）");
        return true;
    }

    public static bool Cancel(long furnitureId, int taskId, out string msg)
    {
        msg = "";
        var stove = QueueState.Find(furnitureId);
        var t = stove?.Tasks.Find(x => x.TaskId == taskId);
        if (t == null) return false;
        if (t.Status != TaskStatus.Cooking)
        {
            QueueState.Remove(furnitureId, taskId);
            msg = "已取消，食材没动过";
            Info("取消 #" + taskId + " " + t.DishName + "：没开工，食材没动过");
            return true;
        }
        if (!_active.TryGetValue(furnitureId, out var rec) || rec.Task != t) return false;
        var f = StoveOps.FindStove(furnitureId);
        var comp = f == null ? null : StoveOps.Comp(f);
        if (comp == null || comp.HasPendingProduct) return false;
        StoveOps.Stop(f);
        var mine = OnBench(f, rec.BenchIds);
        int ok = StoveOps.ReturnToBag(f, mine);
        _active.Remove(furnitureId);
        QueueState.Remove(furnitureId, taskId);
        msg = ok == mine.Count ? "已停火，食材退回背包" : "已停火，有食材留在灶台台面（背包放不下）";
        Info("取消 #" + taskId + " " + t.DishName + "：停火，食材退回背包 " + ok + "/" + mine.Count + " 件");
        return true;
    }

    public static bool Resume(long furnitureId)
    {
        var stove = QueueState.Find(furnitureId);
        if (stove == null || stove.PauseReason != PauseManual) return false;
        Lift(stove, PauseManual);
        return true;
    }

    public static bool StoveView(long furnitureId, out StoveView view)
    {
        view = default;
        var f = StoveOps.FindStove(furnitureId);
        var comp = f == null ? null : StoveOps.Comp(f);
        var cfg = comp == null ? null : StoveOps.CookCfg(comp);
        if (cfg == null) return false;
        bool fuel = cfg.CookType == 1;
        view.Heat = fuel ? "fuel" : "power";
        view.HeatPct = fuel ? StoveOps.FuelPercent(comp) : 100;
        view.Supported = cfg.CookMode == 0;
        if (_active.TryGetValue(furnitureId, out var rec) && comp.State != CookingState.Idle)
        {
            view.Phase = "cooking";
            view.Cooking = rec.Task.DishName;
            view.Progress = (int)(comp.GetCookingProgress() * 100);
        }
        else view.Phase = _pending.ContainsKey(furnitureId) ? "done" : "idle";
        return true;
    }

    private static Dictionary<long, int> Claimed(CookTask self)
    {
        var claimed = new Dictionary<long, int>();
        foreach (var stove in QueueState.Stoves.Values)
            foreach (var t in stove.Tasks)
            {
                if (t == self) continue;
                foreach (var group in t.ReserveGroups)
                    foreach (var id in group)
                        claimed[id] = claimed.TryGetValue(id, out var n) ? n + 1 : 1;
            }
        return claimed;
    }

    private static bool Lost(List<long> ids)
    {
        try
        {
            var im = IngredientPool.IM();
            if (im == null) return true;
            var owners = new HashSet<long>(IngredientPool.StorageOwners());
            foreach (var id in ids)
            {
                var item = im.GetItemData(id);
                if (item == null || !owners.Contains(item.OwnerId)) return true;
            }
            return false;
        }
        catch { return true; }
    }

    private static List<ItemData> OnBench(Furniture f, List<long> ids)
    {
        var mine = new List<ItemData>();
        foreach (var item in StoveOps.Bench(f))
            if (ids.Contains(item.InstanceId)) mine.Add(item);
        return mine;
    }

    private static string Names(List<long> ids) =>
        string.Join("、", ids.Select(x => IngredientPicker.ItemName(x) ?? Hex(x)));

    private static string DishName(int recipeId)
    {
        var recipe = IngredientPool.CM()?.Get_Config_CookingRecipe(recipeId);
        if (recipe == null) return "菜谱" + recipeId;
        return string.IsNullOrEmpty(recipe.RecipeName_Local) ? recipe.RecipeName : recipe.RecipeName_Local;
    }

    private static string Lack(string missing) =>
        string.IsNullOrEmpty(missing) ? "" : "（缺：" + missing + "）";

    private static void Pause(StoveQueue stove, string reason)
    {
        if (stove.PauseReason == reason) return;
        stove.PauseReason = reason;
        Pop("队列已暂停：" + reason);
        Info(Hex(stove.FurnitureId) + " 进入暂停：" + reason);
    }

    private static void Lift(StoveQueue stove, string reason)
    {
        if (stove.PauseReason != reason) return;
        stove.PauseReason = "";
        Info(Hex(stove.FurnitureId) + " 暂停解除：" + reason);
    }

    private static void Block(CookTask t, string reason)
    {
        t.Status = TaskStatus.Blocked;
        t.BlockedReason = reason;
        Pop("有任务挂起：" + reason);
        Info("#" + t.TaskId + " " + t.DishName + " 挂起：" + reason);
    }

    private static void ResumeWorld(string why)
    {
        try
        {
            var world = World();
            if (world == null || !world.IsPause) return;
            world.OnResume();
            Info(why + "：补发 OnResume");
        }
        catch (Exception e) { Warn("补发 OnResume", e); }
    }

    private static bool CookingUiOpen()
    {
        try
        {
            if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return false;
            if (_cookingUiType == null)
                _cookingUiType = Il2CppInterop.Runtime.Il2CppType.From(typeof(WebUI_Cooking));
            return BaseSingleton<ReduxUISystem>.Instance.IsUIActive(_cookingUiType);
        }
        catch { return false; }
    }

    private static long CurrentStoveId()
    {
        try
        {
            if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return 0;
            var state = BaseSingleton<ReduxUISystem>.Instance.GetStateByUI(_cookingUiType)?.TryCast<State_Web_Cooking>();
            return state?.CurrentFurnitureId ?? 0;
        }
        catch { return 0; }
    }

    private static BattleLogicWorld World()
    {
        if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return null;
        try { return BaseSingleton<BattleLogicWorld>.Instance; } catch { return null; }
    }

    private static void Pop(string text)
    {
        try { Ac_PopText_AddPopText.SendAction(text); }
        catch (Exception e) { Warn("飘字", e); }
    }

    private static void Info(string text) => CookQueuePlugin.Log.LogInfo("[CookQueue.Runner] " + text);

    private static void Warn(string step, Exception e) =>
        CookQueuePlugin.Log.LogWarning("[CookQueue.Runner] " + step + "异常: " + e.Message);

    private static string Hex(long id) => "0x" + id.ToString("X");
}
