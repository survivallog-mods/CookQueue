using System.Collections.Generic;
using GameCore.HotUpdate;
using GameCore.HotUpdate.ReduxUI;
using UnityEngine;

namespace SurvivalLog.CookQueue;

internal static class SelfTestHarness
{
    private const long FakeStoveId = -1L;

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
        return BaseSingleton<ReduxUISystem>.IsInstanceCreated
            && BaseSingleton<ReduxUISystem>.Instance.IsUIActive(
                Il2CppInterop.Runtime.Il2CppType.From(typeof(WebUI_Cooking)));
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
        QueueState.Stoves.Remove(FakeStoveId);
        QueueState.SyncReservedIds();
    }

    private static string FakeName(long instanceId) =>
        FakeItemNames.TryGetValue(instanceId, out var name) ? name : null;
}
