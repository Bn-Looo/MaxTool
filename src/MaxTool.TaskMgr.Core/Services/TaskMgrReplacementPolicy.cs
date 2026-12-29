using System;
using System.IO;
using Microsoft.Win32;

namespace MaxTool.TaskMgr.Core.Services
{
    // All decisions run against an injectable store; no dependency on the live registry.
    public sealed record TaskMgrDebuggerValue(string Text, RegistryValueKind Kind);
    public sealed record TaskMgrReplacementJournal(string Owner, TaskMgrDebuggerValue? Previous);
    public interface ITaskMgrReplacementStore
    {
        TaskMgrDebuggerValue? ReadDebugger();
        TaskMgrReplacementJournal? ReadJournal();
        void WriteJournal(TaskMgrReplacementJournal? journal);
        void WriteDebugger(TaskMgrDebuggerValue? value);
    }
    public static class TaskMgrReplacementPolicy
    {
        public static string Command(string exePath, string? args)
        {
            string clean = Path.GetFullPath(exePath.Trim().Trim('"'));
            if (!string.Equals(args?.Trim(), "--taskmgr", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("任务管理器转发参数不正确。");
            return $"\"{clean}\" --taskmgr";
        }
        public static bool Owns(TaskMgrDebuggerValue? live, string command)
            => live?.Kind == RegistryValueKind.String && string.Equals(live.Text.Trim(), command, StringComparison.OrdinalIgnoreCase);
        public static (bool ok, string message) Apply(ITaskMgrReplacementStore store, string command, bool enabled)
        {
            var original = store.ReadDebugger();
            var journal = store.ReadJournal();
            if (enabled)
            {
                if (Owns(original, command)) return (true, "本安装已接管 Windows 任务管理器。");
                if (journal != null && Owns(original, journal.Owner))
                    return (false, "另一份 MaxTool 已接管，请先在其安装中关闭接管。");
                // Reject values the storage implementation cannot losslessly describe.
                if (original != null && original.Kind != RegistryValueKind.String && original.Kind != RegistryValueKind.ExpandString)
                    return (false, "已有转发格式不受支持，未更改。");
                // Write a single recovery record before changing the system entry.
                store.WriteJournal(new TaskMgrReplacementJournal(command, original));
                if (store.ReadDebugger() != original) return (false, "其他软件已变更任务管理器转发，未接管。");
                store.WriteDebugger(new TaskMgrDebuggerValue(command, RegistryValueKind.String));
                if (!Owns(store.ReadDebugger(), command)) return (false, "未读回本安装接管项。");
                return (true, "已设置 MaxTool 任务管理器接管，并保留此前的转发。");
            }
            // Never delete or rewrite a value belonging to another tool or installation.
            if (!Owns(original, command)) return (true, "本安装未接管；保留当前系统任务管理器设置。");
            if (journal != null && !string.Equals(journal.Owner, command, StringComparison.OrdinalIgnoreCase))
                return (false, "接管恢复记录与本安装不符，未修改。");
            var previous = journal?.Previous;
            if (previous != null && previous.Kind != RegistryValueKind.String && previous.Kind != RegistryValueKind.ExpandString)
                return (false, "此前转发记录格式不受支持，未修改。");
            if (store.ReadDebugger() != original) return (false, "任务管理器转发已变化，未修改。");
            store.WriteDebugger(previous);
            if (store.ReadDebugger() != previous) return (false, "还原后读回不一致，保留恢复记录。");
            store.WriteJournal(null);
            return (true, previous == null ? "已移除本安装的任务管理器接管。" : "已恢复此前任务管理器转发。");
        }
    }
}
