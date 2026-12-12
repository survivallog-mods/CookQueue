using System;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;

namespace SurvivalLog.CookQueue;

internal static class CookingUiSync
{
    private const int StartCooking = 4;
    private const int StopCooking = 0;

    internal static void Dispatched(Furniture f, CookingComponent comp)
    {
        StoveRunner.ResumeWorld("派发后界面开着");
        try
        {
            if (OnPage(f.InstanceId))
                Ac_Cooking_UIAction.SendAction(StartCooking, comp.GetCookingProgress(), comp.CookDuration, comp.CookType, f.InstanceId);
        }
        catch (Exception e) { StoveRunner.Warn("界面同步", e); }
    }

    internal static void Stopped(long furnitureId)
    {
        try
        {
            if (OnPage(furnitureId)) Ac_Cooking_UIAction.SendAction(StopCooking, 0f, 0f, 0, furnitureId);
        }
        catch (Exception e) { StoveRunner.Warn("界面同步", e); }
    }

    private static bool OnPage(long furnitureId) =>
        StoveRunner.CookingUiOpen() && StoveRunner.CurrentStoveId() == furnitureId;
}
