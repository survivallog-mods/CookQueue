using System;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;

namespace SurvivalLog.CookQueue;

internal static class CookingUiSync
{
    private const int StartCooking = 4;
    private const int StopCooking = 0;
    private const int CookingResumed = 2;

    internal static void Dispatched(Furniture f, CookingComponent comp)
    {
        var progress = comp.GetCookingProgress();
        Send(StartCooking, progress, comp.CookDuration, comp.CookType, f.InstanceId);
        Send(CookingResumed, progress, comp.CookDuration, 0, f.InstanceId);
    }

    internal static void Stopped(long furnitureId) =>
        Send(StopCooking, 0f, 0f, 0, furnitureId);

    private static void Send(int action, float progress, float duration, int cookType, long furnitureId)
    {
        try
        {
            if (StoveRunner.CookingUiOpen() && StoveRunner.CurrentStoveId() == furnitureId)
                Ac_Cooking_UIAction.SendAction(action, progress, duration, cookType, furnitureId);
        }
        catch (Exception e) { StoveRunner.Warn("界面同步", e); }
    }
}
