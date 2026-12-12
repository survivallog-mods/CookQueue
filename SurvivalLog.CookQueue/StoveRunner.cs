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
    private const string PauseBench = "台面有物品";
    private const string PauseMissing = "灶台不可用";
    private const string BlockShortage = "食材不足";
    private const string BlockMove = "食材搬不上台面";
    private const string BlockReject = "灶台不认这组食材";
    private const string BlockDark = "灶台把这道菜判成了黑暗料理";
    private const string BlockStart = "灶台拒绝开火";
    private const string BlockInterrupted = "烹饪被打断：食材被取走";
    private const float RetrySeconds = 2f;

    private sealed class Active
    {
        public CookTask Task;
        public List<long> BenchIds = new();
        public List<string> Names = new();
    }

    private sealed class Leftover
    {
        public List<long> Ids = new();
        public string DishName = "";
    }

    private static readonly Dictionary<long, Active> _active = new();
    private static readonly Dictionary<long, Leftover> _leftover = new();
    private static readonly Dictionary<int, float> _retryAt = new();
    private static readonly List<(long Id, Furniture F, CookingComponent C)> _idle = new();
    private static readonly string[] AutoPauses = { PauseFuel, PausePower, PauseBench, PauseMissing };
    private static Il2CppSystem.Type _cookingUiType;
    private static BattleLogicWorld _world;
    private static float _nextPoll;
    private static float _detectAt;
    private static bool _uiOpen;
    private static long _uiStoveId;

    public static bool Enqueue(long furnitureId, int recipeId, out string msg) =>
        QueueCommands.Enqueue(furnitureId, recipeId, out msg);

    public static bool Cancel(long furnitureId, int taskId, out string msg) =>
        QueueCommands.Cancel(furnitureId, taskId, out msg);

    public static bool Resume(long furnitureId) => QueueCommands.Resume(furnitureId);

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
        if (_world != null && (QueueState.ReservedItemIds.Count > 0 || _active.Count > 0))
            Info("世界重建：队列清空");
        _world = world;
        QueueState.ClearAll();
        IngredientPool.ClearTabs();
        _active.Clear();
        _leftover.Clear();
        _retryAt.Clear();
    }

    private static void Poll()
    {
        WatchUi();
        foreach (var stove in QueueState.Stoves.Values)
        {
            if (stove.Tasks.Count == 0 && !_leftover.ContainsKey(stove.FurnitureId)) continue;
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
        if (stove.PauseReason == QueueState.PauseManual) return;
        Recover(stove);
        if (!StoveUsable(id, out var f, out var comp, out var cfg)) { Pause(stove, PauseMissing); return; }
        Lift(stove, PauseMissing);
        if (_active.ContainsKey(id)) { SyncHeat(stove, comp, cfg); return; }
        if (comp.State != CookingState.Idle) return;
        var bench = StoveOps.Bench(f);
        if (bench.Count != 0)
        {
            if (!AllLeftover(id, f, bench)) { Pause(stove, PauseBench); return; }
            if (!StoreLeftover(stove, f, bench)) return;
        }
        else _leftover.Remove(id);
        if (!StoveOps.HeatOk(comp, cfg, out var why)) { Pause(stove, why); return; }
        LiftAuto(stove);
        var next = stove.Tasks.Find(x => x.Status == TaskStatus.Queued);
        if (next != null) Dispatch(f, stove, next, comp, cfg);
    }

    private static bool AllLeftover(long id, Furniture f, List<ItemData> bench) =>
        bench.Count != 0 && _leftover.TryGetValue(id, out var done) && OnBench(f, done.Ids).Count == bench.Count;

    private static bool StoreLeftover(StoveQueue stove, Furniture f, List<ItemData> bench)
    {
        try
        {
            var note = ProductStore.Store(f, bench);
            if (note == null) return false;
            Info(Hex(stove.FurnitureId) + " 归置成品（" + _leftover[stove.FurnitureId].DishName + "）：" + (note.Length > 0 ? note : "无处可放"));
        }
        catch (Exception e) { Warn("归置成品", e); return false; }
        _leftover.Remove(stove.FurnitureId);
        return StoveOps.Bench(f).Count == 0;
    }

    private static void SyncHeat(StoveQueue stove, CookingComponent comp, Config_FurnitureCook cfg)
    {
        if (!StoveOps.HeatOk(comp, cfg, out var why)) { Pause(stove, why); return; }
        LiftAuto(stove);
    }

    private static void Recover(StoveQueue stove)
    {
        foreach (var t in stove.Tasks)
        {
            if (t.Status != TaskStatus.Blocked || NoRetry(t.BlockedReason)) continue;
            if (_retryAt.TryGetValue(t.TaskId, out var at) && Time.unscaledTime - at < RetrySeconds) continue;
            _retryAt[t.TaskId] = Time.unscaledTime;
            var groups = IngredientPicker.Pick(t.RecipeId, t.Left, QueueCommands.Claimed(t), out _, out _);
            if (groups.Count == 0) continue;
            _retryAt.Remove(t.TaskId);
            t.ReserveGroups.Clear();
            t.ReserveGroups.AddRange(groups);
            t.BlockedReason = "";
            t.Status = TaskStatus.Queued;
            QueueState.SyncReservedIds();
            Info("#" + t.TaskId + " " + t.DishName + " 挂起恢复：重新选料 " + groups.Count + " 份");
        }
    }

    private static bool NoRetry(string reason) =>
        reason == BlockMove || reason == BlockReject || reason == BlockDark || reason == BlockStart;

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
                        var names = benchIds.Select(x => IngredientPicker.ItemName(x) ?? Hex(x)).ToList();
                        _active.Add(id, new Active { Task = t, BenchIds = benchIds, Names = names });
                        t.Status = TaskStatus.Cooking;
                        Info("派发 #" + t.TaskId + " " + t.DishName + " 第 " + (t.Total - t.Left + 1) + "/" + t.Total
                            + " 份：上台面 " + string.Join("、", names) + "（灶台 " + Hex(id) + "）");
                        if (_uiOpen) ResumeWorld("派发后界面开着");
                        if (_uiOpen) CookingUiSync.Dispatched(f, comp);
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
        var groups = IngredientPicker.Pick(t.RecipeId, t.Left, QueueCommands.Claimed(t), out _, out var missing);
        if (groups.Count == 0)
        {
            _retryAt[t.TaskId] = Time.unscaledTime;
            Block(t, BlockShortage + QueueCommands.Lack(missing));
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
                if (comp != null && comp.State == CookingState.Idle) _idle.Add((kv.Key, f, comp));
            }
            catch (Exception e) { _detectAt = Time.unscaledTime + 0.5f; Warn("读灶台状态 " + Hex(kv.Key), e); }
        }
        for (int i = 0; i < _idle.Count; i++)
        {
            try { OnIdle(_idle[i].Id, _idle[i].F, _idle[i].C); }
            catch (Exception e) { _detectAt = Time.unscaledTime + 0.5f; Warn("收尾 " + Hex(_idle[i].Id), e); }
        }
    }

    private static void OnIdle(long furnitureId, Furniture f, CookingComponent comp)
    {
        var rec = _active[furnitureId];
        var t = rec.Task;
        var stove = QueueState.Find(furnitureId);
        bool product = comp.HasPendingProduct;
        var mine = product ? null : OnBench(f, rec.BenchIds);
        var left = product ? StoveOps.Bench(f) : null;
        _active.Remove(furnitureId);
        if (product)
        {
            var done = new Leftover { DishName = t.DishName };
            foreach (var item in left) done.Ids.Add(item.InstanceId);
            _leftover[furnitureId] = done;
            FinishPortion(stove, t, true);
            Info("出锅 #" + t.TaskId + " " + t.DishName + (t.Left > 0 ? "：成品 " + done.Ids.Count + " 件，剩余 " + t.Left + " 份" : "：成品 " + done.Ids.Count + " 件，全部完成"));
            return;
        }
        int ok = StoveOps.ReturnToBag(f, mine);
        if (mine.Count != rec.BenchIds.Count)
        {
            Block(t, BlockInterrupted);
            Info("打断 #" + t.TaskId + "：台面剩 " + mine.Count + "/" + rec.BenchIds.Count + " 件，退回背包 " + ok + " 件；台面现有 "
                + BenchText(f) + "；本份食材下落 " + WhereText(rec.BenchIds, rec.Names));
            return;
        }
        Pause(stove, QueueState.PauseManual, false);
        Pop(ok == mine.Count ? "这一份已停止，食材退回背包" : "这一份已停止，有食材留在灶台台面（背包放不下）");
        Info("手动停止 #" + t.TaskId + " " + t.DishName + "：食材退回背包 " + ok + " 件");
        FinishPortion(stove, t, false);
    }

    private static string BenchText(Furniture f)
    {
        try
        {
            var parts = new List<string>();
            foreach (var item in StoveOps.Bench(f))
                parts.Add((IngredientPicker.ItemName(item.InstanceId) ?? Hex(item.InstanceId)) + "×" + item.ItemCount);
            return parts.Count > 0 ? string.Join("、", parts) : "无";
        }
        catch (Exception e) { return "读不到（" + e.Message + "）"; }
    }

    private static string WhereText(List<long> ids, List<string> names)
    {
        long bag = 0;
        try { bag = ActionDispatcher.GetLeadingRoleAgentId(); } catch { }
        var im = IngredientPool.IM();
        var parts = new List<string>();
        for (int i = 0; i < ids.Count; i++)
        {
            long id = ids[i];
            string name = IngredientPicker.ItemName(id) ?? (i < names.Count ? names[i] : null) ?? Hex(id);
            string where;
            try
            {
                var item = im?.GetItemData(id);
                where = item == null ? name + "=已不存在" : name + "=" + (item.OwnerId == bag ? "在背包" : "在 " + Hex(item.OwnerId));
            }
            catch (Exception e) { where = name + "=读不到（" + e.Message + "）"; }
            parts.Add(where);
        }
        return string.Join("、", parts);
    }

    private static void FinishPortion(StoveQueue stove, CookTask t, bool done)
    {
        if (t.ReserveGroups.Count > 0) t.ReserveGroups.RemoveAt(0);
        t.Left--;
        if (done) stove.Done++;
        QueueState.SyncReservedIds();
        if (t.Left > 0)
        {
            t.Status = TaskStatus.Queued;
            return;
        }
        QueueState.Remove(stove.FurnitureId, t.TaskId);
        TasksChanged(stove, t);
    }

    internal static void TasksChanged(StoveQueue stove, CookTask t)
    {
        _retryAt.Remove(t.TaskId);
        if (stove.Tasks.Count == 0) LiftAuto(stove);
    }

    internal static List<long> ActiveBench(long furnitureId, CookTask t) =>
        _active.TryGetValue(furnitureId, out var r) && r.Task == t ? r.BenchIds : null;

    internal static void DropRecords(long furnitureId, CookTask t)
    {
        if (_active.TryGetValue(furnitureId, out var r) && r.Task == t) _active.Remove(furnitureId);
    }

    internal static bool StoveUsable(long furnitureId, out Furniture f, out CookingComponent comp, out Config_FurnitureCook cfg)
    {
        f = StoveOps.FindStove(furnitureId);
        comp = f == null ? null : StoveOps.Comp(f);
        cfg = comp == null ? null : StoveOps.CookCfg(comp);
        return cfg != null;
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
        else if (comp.State == CookingState.Idle && AllLeftover(furnitureId, f, StoveOps.Bench(f)))
        {
            var done = _leftover[furnitureId];
            view.Phase = "done";
            view.Cooking = done.DishName;
        }
        else view.Phase = "idle";
        return true;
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

    internal static List<ItemData> OnBench(Furniture f, List<long> ids)
    {
        var mine = new List<ItemData>();
        foreach (var item in StoveOps.Bench(f))
            if (ids.Contains(item.InstanceId)) mine.Add(item);
        return mine;
    }

    private static void Pause(StoveQueue stove, string reason, bool pop = true)
    {
        if (stove.PauseReason == reason) return;
        stove.PauseReason = reason;
        if (pop) Pop("队列已暂停：" + reason);
        Info(Hex(stove.FurnitureId) + " 进入暂停：" + reason);
    }

    private static void LiftAuto(StoveQueue stove)
    {
        foreach (var reason in AutoPauses) Lift(stove, reason);
    }

    internal static void Lift(StoveQueue stove, string reason)
    {
        if (stove.PauseReason != reason) return;
        stove.PauseReason = "";
        Info(Hex(stove.FurnitureId) + " 暂停解除：" + reason);
    }

    private static void Block(CookTask t, string reason)
    {
        if (t.Status == TaskStatus.Blocked && t.BlockedReason == reason) return;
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

    internal static bool CookingUiOpen()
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

    internal static long CurrentStoveId()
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

    internal static void Info(string text) => CookQueuePlugin.Log.LogInfo("[CookQueue.Runner] " + text);

    internal static void Warn(string step, Exception e) =>
        CookQueuePlugin.Log.LogWarning("[CookQueue.Runner] " + step + "异常: " + e.Message);

    internal static string Hex(long id) => "0x" + id.ToString("X");
}
