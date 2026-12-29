using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using MaxTool.TaskMgr.Core.Models;

namespace MaxTool.TaskMgr.Core.Services
{
    public sealed class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

        public List<StartupItemDto> GetAllStartupItems()
        {
            var items = new List<StartupItemDto>();
            ReadHive(Registry.CurrentUser, "HKCU", items);
            ReadHive(Registry.LocalMachine, "HKLM", items);
            return items.OrderByDescending(i => i.Enabled).ThenByDescending(i => i.ImpactRank).ThenBy(i => i.Name).ToList();
        }

        private static void ReadHive(RegistryKey root, string scope, List<StartupItemDto> items)
        {
            try
            {
                using var runKey = root.OpenSubKey(RunKeyPath, false);
                if (runKey == null) return;
                using var approvedKey = root.OpenSubKey(ApprovedKeyPath, false);

                foreach (string valueName in runKey.GetValueNames())
                {
                    string cmd = runKey.GetValue(valueName)?.ToString()?.Trim() ?? string.Empty;
                    if (string.IsNullOrEmpty(cmd)) continue;

                    bool enabled = true;
                    if (approvedKey?.GetValue(valueName) is byte[] raw && raw.Length >= 1)
                    {
                        // Windows 规范：首字节为偶数(0x02/0x06)表示启用，奇数(0x03/0x07)表示禁用
                        enabled = (raw[0] & 0x01) == 0;
                    }

                    string filePath = ExtractExecutablePath(cmd);
                    string publisher = string.Empty;
                    if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                    {
                        try
                        {
                            var fvi = FileVersionInfo.GetVersionInfo(filePath);
                            publisher = fvi.CompanyName?.Trim() ?? string.Empty;
                        }
                        catch { }
                    }

                    var (impact, rank, tip) = ClassifyImpact(valueName, cmd, enabled);
                    items.Add(new StartupItemDto
                    {
                        Id = $"{scope}:{valueName}",
                        Name = valueName,
                        Publisher = string.IsNullOrEmpty(publisher) ? "未知发布者" : publisher,
                        Command = cmd,
                        FilePath = filePath,
                        Scope = scope,
                        Enabled = enabled,
                        Impact = impact,
                        ImpactRank = rank,
                        Tip = tip
                    });
                }
            }
            catch { }
        }

        public ActionResultDto SetEnabled(string id, bool enable)
        {
            int idx = id.IndexOf(':');
            if (idx <= 0) return new ActionResultDto { Ok = false, Message = "启动项标识无效。" };
            string scope = id.Substring(0, idx);
            string name = id.Substring(idx + 1);
            RegistryKey root = scope == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;

            try
            {
                using var approved = root.CreateSubKey(ApprovedKeyPath, true);
                if (approved == null) return new ActionResultDto { Ok = false, Message = "无法写入注册表启动项状态。" };
                byte[] flag = new byte[12];
                flag[0] = enable ? (byte)0x02 : (byte)0x03;
                approved.SetValue(name, flag, RegistryValueKind.Binary);
                return new ActionResultDto
                {
                    Ok = true,
                    Message = $"已{(enable ? "启用" : "禁用")}「{name}」开机自启"
                };
            }
            catch (UnauthorizedAccessException)
            {
                return new ActionResultDto
                {
                    Ok = false,
                    Message = $"「{name}」属于系统级启动项，请以管理员身份运行后再切换。"
                };
            }
            catch (Exception ex)
            {
                return new ActionResultDto { Ok = false, Message = $"修改失败：{ex.Message}" };
            }
        }

        private static string ExtractExecutablePath(string command)
        {
            string s = Environment.ExpandEnvironmentVariables(command.Trim());
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                if (end > 1) return s.Substring(1, end - 1);
            }
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (exeIdx > 0) return s.Substring(0, exeIdx + 4).Trim('"');
            return s.Split(' ')[0].Trim('"');
        }

        private static (string impact, int rank, string tip) ClassifyImpact(string name, string cmd, bool enabled)
        {
            string combo = (name + " " + cmd).ToLowerInvariant();
            if (combo.Contains("maxtool")) return ("低", 1, "建议保留：掌机功耗与快捷侧栏依赖它自启");
            if (combo.Contains("steam") || combo.Contains("epic") || combo.Contains("wegame") || combo.Contains("baidu") || combo.Contains("quark") || combo.Contains("wps"))
                return ("高", 3, enabled ? "开机负载较高，不常用建议禁用" : "已禁用，需要时再手动打开更清爽");
            if (combo.Contains("wallpaper") || combo.Contains("qq") || combo.Contains("wechat") || combo.Contains("discord"))
                return ("中", 2, enabled ? "常驻后台占用内存/显存，按需保留" : "已禁用，不影响手动运行");
            if (combo.Contains("nvidia") || combo.Contains("amd") || combo.Contains("radeon") || combo.Contains("audio") || combo.Contains("realtek"))
                return ("低", 1, "驱动配套组件，建议保留");
            return ("无", 0, enabled ? "普通启动项，可按需开启或禁用" : "已禁用");
        }
    }
}
