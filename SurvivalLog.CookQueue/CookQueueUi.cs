using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using GameCore.HotUpdate;
using GameCore.HotUpdate.ReduxUI;

namespace SurvivalLog.CookQueue;

internal static class CookQueueUi
{
    private const string Tag = "[CookQueue.Ui] ";
    private static readonly Il2CppSystem.Type CookingUiType =
        Il2CppInterop.Runtime.Il2CppType.From(typeof(WebUI_Cooking));
    private static readonly string[] ScriptParts = { "cookqueue.core.js", "cookqueue.rows.js", "cookqueue.panel.js" };

    private static string _bootstrap;
    private static bool _bootstrapTried;
    private static bool _live;
    private static bool _injected;
    private static bool _uiVisible;
    private static float _nextPoll;
    private static float _nextBoot;
    private static long _stoveId;
    private static long _allowedStoveId;
    private static bool _supported;
    private static string _lastSig = "";
    private static int[] _ready;
    private static float _nextReady;
    private static readonly ConcurrentQueue<string> _inbox = new();
    private static readonly Dictionary<string, string> _warned = new();
    private static Il2CppSystem.Action<string> _ackCb;
    private static Il2CppSystem.Action<string> _drainCb;
    private static Il2CppSystem.Action<string> _probeCb;

    internal static void FastPoll()
    {
        if (!_inbox.IsEmpty) RunCommands();
        if (UnityEngine.Time.unscaledTime < _nextPoll) return;
        _nextPoll = UnityEngine.Time.unscaledTime + 0.5f;
        try
        {
            Poll();
        }
        catch (Exception e)
        {
            Warn("轮询", e);
            _nextPoll = UnityEngine.Time.unscaledTime + 2f;
        }
    }

    private static void Poll()
    {
        var web = GetWebView();
        if (web == null) return;
        if (!_bootstrapTried)
        {
            _bootstrapTried = true;
            _bootstrap = ReadBootstrap();
        }
        if (_bootstrap == null) return;

        _drainCb ??= Cb(OnDrain);
        try { web.ExecuteJavaScript("window.__CK__&&__CK__.drain()", _drainCb); }
        catch (Exception e) { Warn("取命令", e); }
        if (_live)
        {
            _probeCb ??= Cb(OnProbe);
            try { web.ExecuteJavaScript("window.__CK__?__CK__.ui():0", _probeCb); }
            catch (Exception e) { Warn("探活", e); _live = false; }
        }
        else if (UnityEngine.Time.unscaledTime >= _nextBoot)
        {
            _nextBoot = UnityEngine.Time.unscaledTime + 1f;
            _ackCb ??= Cb(OnAck);
            try { web.ExecuteJavaScript("(window.__CK__||(" + _bootstrap + "),window.__CK__?'CK_OK':'CK_BAD')", _ackCb); }
            catch (Exception e) { Warn("注入", e); }
        }
        if (_uiVisible)
        {
            try { Push(web, false); }
            catch (Exception e) { Warn("推送", e); }
        }
    }

    private static Il2CppSystem.Action<string> Cb(Action<string> fn) =>
        Il2CppInterop.Runtime.DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string>>(fn);

    private static void OnProbe(string r)
    {
        if (r != "2" && r != "1")
        {
            _live = false;
            return;
        }
        bool visible = r == "2";
        if (visible == _uiVisible) return;
        _uiVisible = visible;
        if (visible) _lastSig = "";
    }

    private static void OnAck(string r)
    {
        if (r != "CK_OK" || _live) return;
        _live = true;
        _lastSig = "";
        if (_injected) return;
        _injected = true;
        CookQueuePlugin.Log.LogInfo(Tag + "页面脚本已注入");
    }

    private static void OnDrain(string result)
    {
        if (!string.IsNullOrEmpty(result) && result != "[]" && result != "\"\"") _inbox.Enqueue(result);
    }

    private static void RunCommands()
    {
        bool handled = false;
        while (_inbox.TryDequeue(out var result))
        {
            long stoveId = CurrentStoveId();
            if (stoveId == 0) stoveId = _stoveId;
            result = result.Replace("\\\"", "\"");
            for (int i = 0; i < result.Length; )
            {
                int at = result.IndexOf("\"op\"", i, StringComparison.Ordinal);
                if (at < 0) break;
                int end = result.IndexOf('}', at);
                if (end < 0) end = result.Length;
                var cmd = result.Substring(at, end - at);
                try
                {
                    Handle(cmd, stoveId);
                }
                catch (Exception e)
                {
                    CookQueuePlugin.Log.LogWarning(Tag + "命令处理异常: " + e.Message + " cmd=" + cmd);
                }
                handled = true;
                i = end;
            }
        }
        if (handled) Push(true);
    }

    private static void Handle(string cmd, long stoveId)
    {
        string op = ExtractStr(cmd, "op");
        if (op == "refresh") return;
        if (op == "enqueue")
        {
            StoveRunner.Enqueue(stoveId, ExtractInt(cmd, "recipeId"), out var msg);
            Pop(msg);
        }
        else if (op == "why")
        {
            if (QueueCommands.Why(ExtractInt(cmd, "recipeId"), out var msg)) Pop(msg);
        }
        else if (op == "cancel")
        {
            StoveRunner.Cancel(stoveId, ExtractInt(cmd, "id"), out var msg);
            Pop(msg);
        }
        else if (op == "resume" && StoveRunner.Resume(stoveId)) Pop("队列继续。");
    }

    private static void Push(Vuplex.WebView.IWebView web, bool force)
    {
        long stoveId = CurrentStoveId();
        if (stoveId == 0) return;
        if (stoveId != _stoveId)
        {
            _stoveId = stoveId;
            _supported = false;
            _nextReady = 0;
        }
        if (_allowedStoveId != stoveId || QueueState.Find(stoveId) == null)
            _allowedStoveId = FillAllowed(stoveId) ? stoveId : 0;
        var view = default(StoveView);
        try
        {
            if (StoveRunner.StoveView(stoveId, out view)) _supported = view.Supported;
            else view.Supported = _supported;
        }
        catch
        {
            view = default;
            view.Supported = _supported;
        }
        var sb = new StringBuilder(96);
        sb.Append(stoveId).Append('|').Append(view.Supported ? 1 : 0).Append('|').Append(view.HeatPct).Append('|')
          .Append(view.Phase).Append('|').Append(view.Progress).Append('|');
        var stove = QueueState.Find(stoveId);
        sb.Append(stove?.PauseReason).Append('|').Append(stove?.Done ?? 0).Append('|');
        var tasks = stove?.Tasks;
        if (tasks != null)
            for (int i = 0; i < tasks.Count; i++)
                sb.Append(tasks[i].TaskId).Append(':').Append((int)tasks[i].Status).Append(':').Append(tasks[i].Left).Append(';');
        var sig = sb.ToString() + ReadySig(stove?.Allowed, force);
        if (!force && sig == _lastSig) return;
        var snap = QueueState.SnapshotJson(stoveId, view, IngredientPicker.ItemName, _ready);
        _ackCb ??= Cb(OnAck);
        try
        {
            web.ExecuteJavaScript("window.__CK__&&__CK__.setData(" + QuoteJs(snap) + ")", _ackCb);
            _lastSig = sig;
        }
        catch (Exception e)
        {
            Warn("推送", e);
            _lastSig = "";
        }
    }

    private static void Push(bool force)
    {
        try
        {
            var web = GetWebView();
            if (web != null) Push(web, force);
        }
        catch (Exception e) { Warn("推送", e); }
    }

    private static string ReadySig(int[] allowed, bool force)
    {
        if (force || UnityEngine.Time.unscaledTime >= _nextReady)
        {
            _nextReady = UnityEngine.Time.unscaledTime + 1f;
            try { _ready = allowed != null ? IngredientPicker.Queueable(allowed, QueueCommands.Claimed(null)) : null; }
            catch (Exception e) { _ready = null; Warn("算可排队清单", e); }
        }
        if (_ready == null) return "";
        var sb = new StringBuilder(_ready.Length * 6);
        foreach (var id in _ready) sb.Append(id).Append(',');
        return sb.ToString();
    }

    private static void Warn(string step, Exception e)
    {
        if (_warned.TryGetValue(step, out var last) && last == e.Message) return;
        _warned[step] = e.Message;
        CookQueuePlugin.Log.LogWarning(Tag + step + "异常: " + e.Message);
    }

    private static bool FillAllowed(long stoveId)
    {
        try
        {
            if (!StoveRunner.StoveUsable(stoveId, out _, out _, out var cfg)) return false;
            QueueState.Stove(stoveId).Allowed = IngredientPicker.AllowedRecipes(cfg);
            return true;
        }
        catch { return false; }
    }

    private static long CurrentStoveId()
    {
        try
        {
            if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return 0;
            return BaseSingleton<ReduxUISystem>.Instance.GetStateByUI(CookingUiType)?.TryCast<State_Web_Cooking>()?.CurrentFurnitureId ?? 0;
        }
        catch { return 0; }
    }

    private static void Pop(string text)
    {
        try { Ac_PopText_AddPopText.SendAction(text); } catch { }
    }

    private static string ExtractStr(string json, string field)
    {
        var tag = "\"" + field + "\"";
        int p = json.IndexOf(tag, StringComparison.Ordinal);
        if (p < 0) return "";
        int c = json.IndexOf(':', p + tag.Length);
        if (c < 0) return "";
        int q1 = json.IndexOf('"', c + 1);
        if (q1 < 0) return "";
        int q2 = json.IndexOf('"', q1 + 1);
        if (q2 < 0) return "";
        return json.Substring(q1 + 1, q2 - q1 - 1);
    }

    private static int ExtractInt(string json, string field)
    {
        var tag = "\"" + field + "\"";
        int p = json.IndexOf(tag, StringComparison.Ordinal);
        if (p < 0) return 0;
        int c = json.IndexOf(':', p + tag.Length);
        if (c < 0) return 0;
        int s = c + 1;
        while (s < json.Length && (char.IsWhiteSpace(json[s]) || json[s] == '"')) s++;
        int v = 0;
        while (s < json.Length && char.IsDigit(json[s])) v = v * 10 + (json[s++] - '0');
        return v;
    }

    private static Vuplex.WebView.IWebView GetWebView()
    {
        try
        {
            if (!BaseSingleton<ReduxUISystem>.IsInstanceCreated) return null;
            var layer = BaseSingleton<ReduxUISystem>.Instance.GetWebUILayer();
            return layer?.canvasWebViewPrefab?.WebView;
        }
        catch { return null; }
    }

    private static string QuoteJs(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        sb.Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                default: sb.Append(ch); break;
            }
        }
        sb.Append('"');
        return sb.ToString();
    }

    private static string ReadBootstrap()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var sb = new StringBuilder();
            foreach (var part in ScriptParts)
            {
                using var sr = new StreamReader(asm.GetManifestResourceStream(asm.GetName().Name + "." + part));
                var text = sr.ReadToEnd().TrimEnd(';', ' ', '\r', '\n', '\t');
                if (sb.Length > 0) sb.Append(',');
                sb.Append(text);
            }
            return sb.ToString();
        }
        catch (Exception e)
        {
            CookQueuePlugin.Log.LogWarning(Tag + "内嵌资源读取失败: " + e.Message);
            return null;
        }
    }
}
