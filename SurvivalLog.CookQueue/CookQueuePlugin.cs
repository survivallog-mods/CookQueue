using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SurvivalLog.CookQueue;

[BepInPlugin(Guid, Name, Version)]
public sealed class CookQueuePlugin : BasePlugin
{
    public const string Guid = "com.local.survivallog.cookqueue";
    public const string Name = "CookQueue";
    public const string Version = "0.1.0";

    internal static new ManualLogSource Log;
    internal static ConfigEntry<bool> CfgEnabled;
    internal static ConfigEntry<int> CfgSelfTest;

    public override void Load()
    {
        CfgEnabled = Config.Bind("General", "Enabled", true,
            "总开关（ModCenter 启停直写）：false = 不注册帧循环且零行为，等效卸载");
        CfgSelfTest = Config.Bind("Dev", "SelfTestRecipe", 0,
            "开发期点检入口（收尾任务会删）：非 0 时烹饪界面第一次打开后跑一遍点检；0 = 关");

        Log = base.Log;

        if (!CfgEnabled.Value)
        {
            Log.LogInfo("[CookQueue] Enabled=false，本会话不加载");
            return;
        }

        if (!ClassInjector.IsTypeRegisteredInIl2Cpp<QueueTicker>())
            ClassInjector.RegisterTypeInIl2Cpp<QueueTicker>();
        var go = new GameObject("CookQueue.Ticker");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<QueueTicker>();

        Log.LogInfo("[CookQueue] ticker ready");
    }
}

internal sealed class QueueTicker : MonoBehaviour
{
    public QueueTicker(IntPtr ptr) : base(ptr) { }
    public QueueTicker() { }

    public void Update()
    {
        StoveRunner.FastPoll();
        CookQueueUi.FastPoll();
        SelfTestHarness.Tick();
    }
}
