using System;
using System.Collections.Generic;
using System.Text;

namespace SurvivalLog.CookQueue;

public enum TaskStatus
{
    Queued = 0,
    Cooking = 1,
    Blocked = 2,
    Done = 3,
}

public sealed class CookTask
{
    public int TaskId;
    public int RecipeId;
    public string DishName = "";
    public int IconId;
    public int Left;
    public int Total;
    public TaskStatus Status;
    public string BlockedReason = "";
    public readonly List<List<long>> ReserveGroups = new();
}

public sealed class StoveQueue
{
    public long FurnitureId;
    public readonly List<CookTask> Tasks = new();
    public string PauseReason = "";
    public int Done;
    public int[] Allowed = new int[0];
}

public struct StoveView
{
    public string Heat;
    public int HeatPct;
    public string Phase;
    public string Cooking;
    public int Progress;
    public bool Supported;
}

public static class QueueState
{
    public const string PauseManual = "手动停止";

    private static int _nextId = 1;

    public static readonly Dictionary<long, StoveQueue> Stoves = new();
    public static readonly HashSet<long> ReservedItemIds = new();

    public static StoveQueue Stove(long furnitureId)
    {
        if (!Stoves.TryGetValue(furnitureId, out var stove))
        {
            stove = new StoveQueue { FurnitureId = furnitureId };
            Stoves.Add(furnitureId, stove);
        }
        return stove;
    }

    public static StoveQueue Find(long furnitureId) =>
        Stoves.TryGetValue(furnitureId, out var stove) ? stove : null;

    public static int Add(StoveQueue stove, CookTask t)
    {
        t.TaskId = _nextId++;
        stove.Tasks.Add(t);
        return t.TaskId;
    }

    public static bool Remove(long furnitureId, int taskId)
    {
        var stove = Find(furnitureId);
        if (stove == null) return false;
        var t = stove.Tasks.Find(x => x.TaskId == taskId);
        if (t == null) return false;
        stove.Tasks.Remove(t);
        SyncReservedIds();
        return true;
    }

    public static void SyncReservedIds()
    {
        ReservedItemIds.Clear();
        foreach (var stove in Stoves.Values)
            foreach (var t in stove.Tasks)
                foreach (var group in t.ReserveGroups)
                    foreach (var id in group)
                        ReservedItemIds.Add(id);
    }

    public static void ClearAll()
    {
        Stoves.Clear();
        ReservedItemIds.Clear();
        _nextId = 1;
    }

    public static string SnapshotJson(long furnitureId, in StoveView view, Func<long, string> itemName, int[] ok = null)
    {
        var stove = Find(furnitureId);
        var sb = new StringBuilder(256);
        sb.Append("{\"stove\":{\"heat\":\"").Append(Escape(view.Heat))
          .Append("\",\"heatPct\":").Append(view.HeatPct)
          .Append(",\"phase\":\"").Append(Escape(view.Phase))
          .Append("\",\"cooking\":\"").Append(Escape(view.Cooking))
          .Append("\",\"progress\":").Append(view.Progress)
          .Append("},\"stoveId\":\"").Append(furnitureId)
          .Append("\",\"supported\":").Append(view.Supported ? "true" : "false")
          .Append(",\"pause\":\"").Append(Escape(stove?.PauseReason))
          .Append("\",\"resume\":").Append(stove != null && stove.PauseReason == PauseManual ? "true" : "false")
          .Append(",\"reserved\":").Append(CountReserved(itemName))
          .Append(",\"done\":").Append(stove?.Done ?? 0)
          .Append(",\"allowed\":[");
        AppendInts(sb, stove?.Allowed);
        sb.Append("],\"ok\":");
        if (ok != null)
        {
            sb.Append('[');
            AppendInts(sb, ok);
            sb.Append(']');
        }
        else sb.Append("null");
        sb.Append(",\"tasks\":[");
        var tasks = stove?.Tasks;
        if (tasks != null)
            for (int i = 0; i < tasks.Count; i++)
            {
                if (i > 0) sb.Append(',');
                AppendTask(sb, tasks[i], itemName);
            }
        sb.Append("]}");
        return sb.ToString();
    }

    private static int CountReserved(Func<long, string> itemName)
    {
        int n = 0;
        foreach (var id in ReservedItemIds)
            if (!string.IsNullOrEmpty(itemName(id))) n++;
        return n;
    }

    private static void AppendInts(StringBuilder sb, int[] values)
    {
        if (values == null) return;
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(values[i]);
        }
    }

    private static void AppendTask(StringBuilder sb, CookTask t, Func<long, string> itemName)
    {
        sb.Append("{\"id\":").Append(t.TaskId)
          .Append(",\"name\":\"").Append(Escape(t.DishName))
          .Append("\",\"icon\":").Append(t.IconId)
          .Append(",\"left\":").Append(t.Left)
          .Append(",\"total\":").Append(t.Total)
          .Append(",\"status\":\"").Append(StatusStr(t.Status))
          .Append("\",\"reason\":\"").Append(Escape(t.BlockedReason))
          .Append("\",\"inged\":[");
        var groups = t.ReserveGroups;
        if (groups.Count > 0)
        {
            var first = groups[0];
            for (int i = 0; i < first.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(Escape(itemName(first[i]))).Append('"');
            }
        }
        sb.Append("]}");
    }

    private static string StatusStr(TaskStatus s) => s switch
    {
        TaskStatus.Queued => "queued",
        TaskStatus.Cooking => "cooking",
        TaskStatus.Blocked => "blocked",
        _ => "done",
    };

    private static string Escape(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\');
            else if (c < 0x20)
            {
                sb.Append("\\u").Append(((int)c).ToString("x4"));
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
