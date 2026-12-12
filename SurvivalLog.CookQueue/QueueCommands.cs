using System;
using System.Collections.Generic;

namespace SurvivalLog.CookQueue;

internal static class QueueCommands
{
    internal static bool Enqueue(long furnitureId, int recipeId, out string msg)
    {
        msg = "这个灶台做不了这道菜";
        var f = StoveOps.FindStove(furnitureId);
        var comp = f == null ? null : StoveOps.Comp(f);
        var cfg = comp == null ? null : StoveOps.CookCfg(comp);
        if (cfg == null || cfg.CookMode != 0 || !IngredientPicker.StoveAllows(recipeId, cfg)) return false;
        var claimed = Claimed(null);
        var groups = IngredientPicker.Pick(recipeId, 1, claimed, out var fail, out var missing);
        if (groups.Count == 0)
        {
            msg = fail == PickFail.BigStack ? "有食材是整堆的，先拆堆再排队" : "食材不足，无法加入" + Lack(missing);
            var why = IngredientPicker.Explain(recipeId, claimed, furnitureId);
            StoveRunner.Info("入队失败 " + DishName(recipeId) + "(" + recipeId + ")，灶台 " + StoveRunner.Hex(furnitureId) + "：" + msg
                + (fail == PickFail.BigStack ? Lack(missing) : "") + "；取料池 " + IngredientPicker.CollectOwners().Count + " 个容器"
                + (why.Length > 0 ? "；" + why : ""));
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
        StoveRunner.Info("入队 #" + t.TaskId + " " + t.DishName + " ×" + t.Left + "（灶台 " + StoveRunner.Hex(furnitureId) + "）");
        return true;
    }

    internal static bool Cancel(long furnitureId, int taskId, out string msg)
    {
        msg = "任务不存在";
        var stove = QueueState.Find(furnitureId);
        var t = stove?.Tasks.Find(x => x.TaskId == taskId);
        if (t == null) return false;
        string note = "没开工，食材没动过";
        msg = "已取消，食材没动过";
        try
        {
            bool gone = !StoveRunner.StoveUsable(furnitureId, out var f, out var comp, out _);
            bool fresh = t.Status == TaskStatus.Cooking && !gone && comp.HasPendingProduct;
            var ids = StoveRunner.ActiveBench(furnitureId, t);
            if (fresh)
            {
                msg = "这一份刚出锅，不能取消";
                return false;
            }
            if (gone && ids != null)
            {
                msg = "已取消（灶台已不在）";
                note = "灶台已不在，丢掉在制记录";
            }
            else if (ids != null)
            {
                StoveOps.Stop(f);
                CookingUiSync.Stopped(furnitureId);
                var mine = StoveRunner.OnBench(f, ids);
                int ok = StoveOps.ReturnToBag(f, mine);
                msg = ok == mine.Count ? "已停火，食材退回背包" : "已停火，有食材留在灶台台面（背包放不下）";
                note = "停火，食材退回背包 " + ok + "/" + mine.Count + " 件";
            }
        }
        catch (Exception e)
        {
            StoveRunner.Warn("取消 #" + taskId + " " + t.DishName, e);
            msg = "取消失败，请稍后再试";
            return false;
        }
        StoveRunner.Info("取消 #" + taskId + " " + t.DishName + "：" + note);
        StoveRunner.DropRecords(furnitureId, t);
        QueueState.Remove(furnitureId, taskId);
        StoveRunner.TasksChanged(stove, t);
        return true;
    }

    internal static bool Why(int recipeId, out string msg)
    {
        msg = "食材不足，无法加入";
        var groups = IngredientPicker.Pick(recipeId, 1, Claimed(null), out var fail, out var missing);
        if (groups.Count > 0) return false;
        if (IngredientPicker.Pick(recipeId, 1, null, out _, out _).Count > 0)
            msg = (missing.Length > 0 ? missing : "食材") + "已被队列里排在前面的任务占用";
        else if (fail == PickFail.BigStack) msg = "有食材是整堆的，先拆堆再排队";
        else msg += Lack(missing);
        return true;
    }

    internal static bool Resume(long furnitureId)
    {
        var stove = QueueState.Find(furnitureId);
        if (stove == null || stove.PauseReason != QueueState.PauseManual) return false;
        StoveRunner.Lift(stove, QueueState.PauseManual);
        return true;
    }

    internal static Dictionary<long, int> Claimed(CookTask self)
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

    internal static string Lack(string missing) =>
        string.IsNullOrEmpty(missing) ? "" : "（缺：" + missing + "）";

    internal static string DishName(int recipeId)
    {
        var recipe = IngredientPool.CM()?.Get_Config_CookingRecipe(recipeId);
        if (recipe == null) return "菜谱" + recipeId;
        return string.IsNullOrEmpty(recipe.RecipeName_Local) ? recipe.RecipeName : recipe.RecipeName_Local;
    }
}
