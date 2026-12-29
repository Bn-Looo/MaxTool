using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace MaxTool.App.Services;

public sealed record AiApiToolDef(string Name, string Description, string MinPermission, object InputSchema);

public sealed record AiApiCallResult(bool Ok, object Data, string? Error = null, int StatusCode = 200);

public sealed record AiApiSaveSnapshot(bool Enabled, string PermissionLevel, int Port, string Token);

public sealed record AiApiSaveOutcome(
	bool Ok,
	bool Persisted,
	bool RuntimeApplied,
	AiApiSaveSnapshot Effective,
	string Message);

/// <summary>
/// 纯 .NET 8 本地回环 AI 接口服务（127.0.0.1），同时提供：
/// 1. 标准 MCP Streamable HTTP（POST /mcp，JSON-RPC 2.0）
/// 2. 轻量 REST HTTP（GET /api/v1/health|status|processes|spikes，POST /api/v1/action）
/// 硬安全底线：仅绑定 Loopback、强制常量时间密钥校验、仅开放白名单工具并按权限等级拦截。
/// 零第三方依赖、零 GPL 代码，无需 urlacl。
/// </summary>
public sealed class LocalAiApiService : IDisposable
{
	public const int DefaultPort = 28765;
	private const int MaxBodyBytes = 256 * 1024;
	private const int MaxHeaderBytes = 16 * 1024;

	private static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		WriteIndented = false
	};

	private readonly Func<string, JsonElement, Task<AiApiCallResult>> _toolHandler;
	private readonly Func<string> _versionProvider;
	private readonly Action<string> _log;
	private readonly object _gate = new object();

	private TcpListener? _listener;
	private CancellationTokenSource? _cts;
	private Task? _acceptTask;
	// 跨重启代次共享预算：旧代执行中的已授权硬件操作不被强行中断，也不能无限叠加。
	private readonly SemaphoreSlim _connectionBudget = new(16, 16);
	private static readonly TimeSpan RequestReadDeadline = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan ResponseWriteDeadline = TimeSpan.FromSeconds(10);
	private volatile bool _enabled;
	private volatile bool _listening;
	private volatile int _port = DefaultPort;
	private volatile string _permissionLevel = "read_only";
	private volatile string _token = string.Empty;
	private volatile string _lastError = string.Empty;

	private static readonly AiApiToolDef[] ToolCatalog = new[]
	{
		new AiApiToolDef("get_status", "读取 MaxTool 当前硬件遥测、CPU/GPU 温度与功耗、风扇、帧率、电池与华硕/竖屏状态", "read_only", EmptySchema()),
		new AiApiToolDef("list_processes", "读取任务管理器进程列表，支持按 cpu 或 mem 排序及返回条数 top", "read_only", new { type = "object", properties = new { top = new { type = "integer", description = "返回前 N 个进程（默认 30，最多 100）" }, sort = new { type = "string", @enum = new[] { "cpu", "mem" } } } }),
		new AiApiToolDef("get_recent_spikes", "读取近 15 分钟资源波峰与卡顿现场摘要（含任务管理器历史波峰）", "read_only", EmptySchema()),
		new AiApiToolDef("check_file_locks", "查询某个文件或目录当前被哪些进程占用", "read_only", new { type = "object", required = new[] { "path" }, properties = new { path = new { type = "string", description = "要检查的本地文件或目录路径" } } }),
		new AiApiToolDef("set_tdp", "设置当前设备 TDP 功耗上限（瓦），走原有安全限幅", "tune", new { type = "object", required = new[] { "watts" }, properties = new { watts = new { type = "integer", description = "目标瓦数" } } }),
		new AiApiToolDef("set_fan_mode", "设置风扇模式（auto/curve/max/turbo/manual）及可选手动转速百分比；交还系统自动时需携带 get_status 返回的 fanControlLease", "tune", new { type = "object", required = new[] { "mode" }, properties = new { mode = new { type = "string", @enum = new[] { "auto", "curve", "max", "turbo", "manual" } }, percent = new { type = "integer" }, fanLease = new { type = "string", description = "已接管风扇时切回 auto 所需的接管编号（由 get_status.fanControlLease 返回）" } } }),
		new AiApiToolDef("set_refresh_rate", "设置主屏刷新率（Hz）", "tune", new { type = "object", required = new[] { "hz" }, properties = new { hz = new { type = "integer" } } }),
		new AiApiToolDef("set_overlay", "开关或切换监控悬浮窗档位（0=关，1=通用，2=紧凑，3-5=自定义）及背景色", "tune", new { type = "object", properties = new { level = new { type = "integer" }, bgColor = new { type = "string" }, bgOpacity = new { type = "number" } } }),
		new AiApiToolDef("clean_memory", "执行一次安全内存清理", "tune", EmptySchema()),
		new AiApiToolDef("set_asus_gpu_power", "调节华硕 ROG 独显动态加速功耗（5-25W）和温度上限（75-87°C）", "tune", new { type = "object", properties = new { dynamicBoostWatts = new { type = "integer" }, tempTargetC = new { type = "integer" }, reset = new { type = "boolean" } } }),
		new AiApiToolDef("set_process_eco_mode", "切换指定 PID 进程的效率模式（EcoQoS）", "tune", new { type = "object", required = new[] { "pid", "enable" }, properties = new { pid = new { type = "integer" }, enable = new { type = "boolean" } } }),
		new AiApiToolDef("set_process_priority", "设置指定 PID 进程优先级（idle/below_normal/normal/above_normal/high）", "tune", new { type = "object", required = new[] { "pid", "level" }, properties = new { pid = new { type = "integer" }, level = new { type = "string" } } }),
		new AiApiToolDef("trim_process_memory", "回收指定 PID 进程空闲工作集内存", "tune", new { type = "object", required = new[] { "pid" }, properties = new { pid = new { type = "integer" } } }),
		new AiApiToolDef("kill_process", "结束指定 PID 进程树（受保护与反作弊进程自动拒绝）", "full", new { type = "object", required = new[] { "pid" }, properties = new { pid = new { type = "integer" } } }),
		new AiApiToolDef("set_process_frozen", "暂停或恢复指定 PID 进程（受保护进程自动拒绝）", "full", new { type = "object", required = new[] { "pid", "freeze" }, properties = new { pid = new { type = "integer" }, freeze = new { type = "boolean" } } }),
		new AiApiToolDef("set_asus_gpu_mode", "切换华硕 ROG 显示模式（standard/eco/optimized/ultimate）", "full", new { type = "object", required = new[] { "mode" }, properties = new { mode = new { type = "string", @enum = new[] { "standard", "eco", "optimized", "ultimate" } } } }),
		// v0.66i 补齐：只读扩展
		new AiApiToolDef("list_startup_items", "查看全部开机启动项（含名称、状态与启动影响）", "read_only", EmptySchema()),
		new AiApiToolDef("list_process_rules", "查看任务管理器中已保存的进程自动规则", "read_only", EmptySchema()),
		new AiApiToolDef("list_color_profiles", "查看当前主屏可用的 ICC/ICM 校色文件列表与当前启用项", "read_only", EmptySchema()),
		new AiApiToolDef("get_battery_health", "读取电池健康度、设计/满充容量与循环次数详情", "read_only", EmptySchema()),
		new AiApiToolDef("get_egpu_status", "读取外置显卡坞/N卡连接状态与实时温度/功耗/频率传感器", "read_only", EmptySchema()),
		new AiApiToolDef("list_windows_optimize_states", "读取 Windows 高级优化项与预设的当前状态", "read_only", EmptySchema()),
		new AiApiToolDef("check_app_update", "检查 MaxTool 是否有新版本可更新", "read_only", EmptySchema()),
		// v0.66i 补齐：性能/显示/声音/输入法/任务管理/界面操控（tune）
		new AiApiToolDef("toggle_task_manager", "打开或关闭 MaxTool 内置任务管理器窗口", "tune", new { type = "object", properties = new { toggleIfOpen = new { type = "boolean", description = "已打开时是否关闭（默认 true）" } } }),
		new AiApiToolDef("toggle_dual_ime", "呼出、切换或关闭双模输入法（touch=触屏，gamepad=手柄，close=关闭）", "tune", new { type = "object", required = new[] { "mode" }, properties = new { mode = new { type = "string", @enum = new[] { "touch", "gamepad", "close" } } } }),
		new AiApiToolDef("trim_all_background_memory", "一键回收全部后台进程的空闲工作集内存", "tune", EmptySchema()),
		new AiApiToolDef("set_brightness", "调节内屏亮度（0-100%）", "tune", new { type = "object", required = new[] { "percent" }, properties = new { percent = new { type = "integer" } } }),
		new AiApiToolDef("set_volume", "调节系统主音量（0-100%）", "tune", new { type = "object", required = new[] { "percent" }, properties = new { percent = new { type = "integer" } } }),
		new AiApiToolDef("set_hdr", "开关主屏 HDR", "tune", new { type = "object", required = new[] { "enable" }, properties = new { enable = new { type = "boolean" } } }),
		new AiApiToolDef("set_color_profile", "切换当前主屏的 ICC/ICM 校色文件（必须携带 list_color_profiles 返回的 targetId 以防切主屏误改）", "tune", new { type = "object", required = new[] { "fileName", "targetId" }, properties = new { fileName = new { type = "string" }, targetId = new { type = "string", description = "由 list_color_profiles 返回的主显示器身份 targetId" } } }),
		new AiApiToolDef("set_rtss_fps_limit", "设置 RTSS 全局锁帧上限（0 表示不限帧）", "tune", new { type = "object", required = new[] { "fps" }, properties = new { fps = new { type = "integer" } } }),
		new AiApiToolDef("set_cpu_boost", "切换 CPU 睿频模式（off/efficient/aggressive）", "tune", new { type = "object", required = new[] { "mode" }, properties = new { mode = new { type = "string", @enum = new[] { "off", "efficient", "aggressive" } } } }),
		new AiApiToolDef("set_cpu_max_freq", "设置 CPU 最大频率限制（MHz）或开关频率优化", "tune", new { type = "object", properties = new { enabled = new { type = "boolean" }, mhz = new { type = "integer" }, auto = new { type = "boolean" } } }),
		new AiApiToolDef("set_cpu_epp", "设置 CPU 能效偏好（EPP 0-100，越大越偏向性能）", "tune", new { type = "object", required = new[] { "value" }, properties = new { value = new { type = "integer" } } }),
		new AiApiToolDef("set_charge_limit", "设置电池充电上限开关与目标百分比（40-100）", "tune", new { type = "object", properties = new { enabled = new { type = "boolean" }, percent = new { type = "integer" } } }),
		new AiApiToolDef("set_amd_rsr", "切换 AMD RSR 驱动级超分开关", "tune", EmptySchema()),
		new AiApiToolDef("set_steady_eco", "设置稳态省电模式（off/auto/always，兼容 game）", "tune", new { type = "object", required = new[] { "mode" }, properties = new { mode = new { type = "string", @enum = new[] { "off", "auto", "always", "game" } } } }),
		new AiApiToolDef("toggle_qam", "呼出或隐藏快捷侧栏", "tune", EmptySchema()),
		new AiApiToolDef("show_console", "呼出 MaxTool 主界面并可选跳转到指定页签", "tune", new { type = "object", properties = new { tab = new { type = "string" }, subtab = new { type = "string" } } }),
		new AiApiToolDef("toggle_global_wheel", "呼出或关闭全局快捷轮盘", "tune", EmptySchema()),
		new AiApiToolDef("toggle_freeze_game", "暂停（冻结）或恢复当前前台游戏进程", "tune", EmptySchema()),
		new AiApiToolDef("export_diagnostic_bundle", "导出脱敏诊断包（含近 15 分钟卡顿现场与日志）", "tune", EmptySchema()),
		new AiApiToolDef("set_disabled_modules", "按需停用或恢复 MaxTool 可选功能模块（如 egpu/ime/taskmgr 等）", "tune", new { type = "object", required = new[] { "disabledModules" }, properties = new { disabledModules = new { type = "array", items = new { type = "string" } } } }),
		// v0.66i 补齐：完整控制权限（高权限工具，破坏性操作带 confirm:true 确认）
		new AiApiToolDef("set_startup_item", "启用或禁用指定开机启动项（通过 list_startup_items 获取 id）", "full", new { type = "object", required = new[] { "id", "enable" }, properties = new { id = new { type = "string" }, enable = new { type = "boolean" } } }),
		new AiApiToolDef("restart_process", "重启指定 PID 的进程", "full", new { type = "object", required = new[] { "pid" }, properties = new { pid = new { type = "integer" } } }),
		new AiApiToolDef("set_process_affinity", "为指定 PID 设置自定义 CPU 核心亲和力位掩码（十进制整数）", "full", new { type = "object", required = new[] { "pid", "mask" }, properties = new { pid = new { type = "integer" }, mask = new { type = "integer" } } }),
		new AiApiToolDef("apply_process_rule", "为指定进程名应用并保存任务管理器自动规则", "full", new { type = "object", required = new[] { "exeName", "rule" }, properties = new { exeName = new { type = "string" }, rule = new { type = "string" }, pid = new { type = "integer" } } }),
		new AiApiToolDef("set_replace_system_taskmgr", "开启或还原「替换系统任务管理器」注册表接管", "full", new { type = "object", required = new[] { "enable" }, properties = new { enable = new { type = "boolean" } } }),
		new AiApiToolDef("manage_component", "安装或卸载外部驱动/组件（install_vigem/install_hidhide/install_steamdeck/uninstall_steamdeck/install_slot）", "full", new { type = "object", required = new[] { "action" }, properties = new { action = new { type = "string" }, slot = new { type = "string" } } }),
		new AiApiToolDef("apply_windows_optimize", "应用或还原 Windows 高级优化预设（presetId）或单项（id+index/revert）", "full", new { type = "object", properties = new { presetId = new { type = "string" }, id = new { type = "string" }, index = new { type = "integer" }, revert = new { type = "boolean" } } }),
		new AiApiToolDef("download_apply_app_update", "下载并应用 MaxTool 最新更新包（需 confirm=true）", "full", new { type = "object", required = new[] { "confirm" }, properties = new { confirm = new { type = "boolean" } } }),
		new AiApiToolDef("regenerate_ai_token", "重置本地 AI 接口访问密钥（需 confirm=true）", "full", new { type = "object", required = new[] { "confirm" }, properties = new { confirm = new { type = "boolean" } } }),
		new AiApiToolDef("reset_app_settings", "重置界面自定义与可选模块停用状态为安全默认（需 confirm=true）", "full", new { type = "object", required = new[] { "confirm" }, properties = new { confirm = new { type = "boolean" } } }),
		new AiApiToolDef("reboot_pc", "重启本机电脑（需 confirm=true 确认防误触）", "full", new { type = "object", required = new[] { "confirm" }, properties = new { confirm = new { type = "boolean" } } })
	};

	public LocalAiApiService(Func<string, JsonElement, Task<AiApiCallResult>> toolHandler, Func<string> versionProvider, Action<string> log)
	{
		_toolHandler = toolHandler;
		_versionProvider = versionProvider;
		_log = log;
	}

	public static string NormalizePermissionLevel(string? raw)
	{
		return (raw ?? "read_only").Trim().ToLowerInvariant() switch
		{
			"tune" => "tune",
			"full" => "full",
			_ => "read_only"
		};
	}

	public static int NormalizePort(int port)
	{
		return (port >= 1024 && port <= 65535) ? port : DefaultPort;
	}

	public static string GenerateToken()
	{
		byte[] bytes = new byte[16];
		RandomNumberGenerator.Fill(bytes);
		return Convert.ToHexString(bytes).ToLowerInvariant();
	}

	public int Port => _port;
	public bool IsListening => _listening;

	public object GetStatus() => GetStatus(persisted: true, persistError: null);

	public object GetStatus(bool persisted, string? persistError)
	{
		int port = _port;
		return new
		{
			enabled = _enabled,
			listening = _listening,
			port,
			permissionLevel = _permissionLevel,
			tokenConfigured = !string.IsNullOrEmpty(_token),
			lastError = _lastError,
			persisted,
			persistError = persisted ? string.Empty : (persistError ?? string.Empty),
			endpointUrl = $"http://127.0.0.1:{port}",
			mcpUrl = $"http://127.0.0.1:{port}/mcp"
		};
	}

	internal static string? ApplyReloadedAuthorization(AiApiSaveSnapshot requested, Func<AiApiSaveSnapshot, bool> apply)
	{
		var safe = new AiApiSaveSnapshot(false, "read_only", requested.Port, string.Empty);
		string? CloseAndConfirm()
		{
			try { if (!apply(safe)) return null; } catch (Exception) { }
			return "其他设置已载入，但未能确认 AI 监听已停止；请核对接口状态，不能视为撤权成功。";
		}
		if (!requested.Enabled) return CloseAndConfirm();
		try
		{
			if (!string.IsNullOrWhiteSpace(requested.Token) && apply(requested))
				return null;
		}
		catch (Exception) { /* fail closed; never retain the previous elevated listener */ }
		return CloseAndConfirm() ?? "其他设置已载入，AI 接口未生效且当前已关闭：请检查凭据和端口后重新保存。";
	}

	public static AiApiSaveOutcome ExecuteSaveTransition(
		AiApiSaveSnapshot previous,
		AiApiSaveSnapshot requested,
		Action<AiApiSaveSnapshot> persist,
		Func<AiApiSaveSnapshot, bool> applyListener)
	{
		static int Rank(string p) => p == "full" ? 2 : p == "tune" ? 1 : 0;
		bool reduce = !requested.Enabled || Rank(requested.PermissionLevel) < Rank(previous.PermissionLevel);

		// 关闭或降权优先立即收紧运行时监听态，确保安全边界先落地
		if (reduce)
		{
			var safeTarget = new AiApiSaveSnapshot(
				requested.Enabled && previous.Enabled,
				requested.PermissionLevel,
				previous.Port,
				previous.Token);
			applyListener(safeTarget);
		}

		bool persistedNew = false;
		try
		{
			persist(requested);
			persistedNew = true;
			bool listening = applyListener(requested);
			if (requested.Enabled && !listening)
			{
				throw new InvalidOperationException("端口监听失败");
			}
			return new AiApiSaveOutcome(true, true, true, requested, string.Empty);
		}
		catch (Exception ex)
		{
			var fallback = new AiApiSaveSnapshot(
				requested.Enabled && previous.Enabled,
				reduce ? requested.PermissionLevel : previous.PermissionLevel,
				previous.Port,
				previous.Token);
			applyListener(fallback);

			bool persisted = false;
			string msg;
			if (!persistedNew)
			{
				msg = reduce
					? "当前会话已按更安全状态生效（已停用/降权），但写入磁盘失败，重启软件后可能还原旧配置：" + ex.Message
					: "AI 设置写入磁盘失败，本次未启用/未变更监听：" + ex.Message;
				return new AiApiSaveOutcome(false, false, reduce, fallback, msg);
			}

			try
			{
				persist(fallback);
				persisted = true;
				msg = "AI 设置未生效，已回滚原配置：" + ex.Message;
			}
			catch (Exception rollbackEx)
			{
				persisted = false;
				msg = "AI 设置未生效，且回滚写入磁盘失败，重启后可能不一致：" + ex.Message + "；回滚错误：" + rollbackEx.Message;
			}
			return new AiApiSaveOutcome(false, persisted, false, fallback, msg);
		}
	}

	public string BuildMcpConfigJson()
	{
		var obj = new
		{
			mcpServers = new Dictionary<string, object>
			{
				["maxtool"] = new
				{
					url = $"http://127.0.0.1:{_port}/mcp",
					headers = new Dictionary<string, string>
					{
						["Authorization"] = "Bearer " + _token
					}
				}
			}
		};
		return JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true });
	}

	public string BuildApiGuideText()
	{
		int port = _port;
		string perm = _permissionLevel;
		StringBuilder sb = new StringBuilder();
		sb.AppendLine($"MaxTool 本地 AI 接口（权限档位：{perm}，仅限本机 127.0.0.1）");
		sb.AppendLine($"MCP 地址：http://127.0.0.1:{port}/mcp");
		sb.AppendLine("认证请求头：Authorization: Bearer <本机密钥>（密钥仅随手动复制的 MCP 配置提供）");
		sb.AppendLine();
		sb.AppendLine("HTTP REST 接口：");
		sb.AppendLine($"  GET  http://127.0.0.1:{port}/api/v1/health");
		sb.AppendLine($"  GET  http://127.0.0.1:{port}/api/v1/status");
		sb.AppendLine($"  GET  http://127.0.0.1:{port}/api/v1/processes?top=30&sort=cpu");
		sb.AppendLine($"  GET  http://127.0.0.1:{port}/api/v1/spikes");
		sb.AppendLine($"  POST http://127.0.0.1:{port}/api/v1/action  {{\"tool\":\"set_tdp\",\"args\":{{\"watts\":25}}}}");
		sb.AppendLine();
		sb.AppendLine($"当前档位可用工具（共 {ToolCatalog.Count(t => IsAllowed(t.MinPermission, perm))} 项）：");
		foreach (var t in ToolCatalog.Where(t => IsAllowed(t.MinPermission, perm)))
		{
			sb.AppendLine($"  - {t.Name}: {t.Description}");
		}
		return sb.ToString();
	}

	public string BuildAiSkillMarkdown()
	{
		int port = _port;
		string perm = _permissionLevel;
		var allowedTools = ToolCatalog.Where(t => IsAllowed(t.MinPermission, perm)).ToList();
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("---");
		sb.AppendLine("name: maxtool-control");
		sb.AppendLine("description: 通过本机 MCP/HTTP 接口读取 MaxTool 硬件状态、排查卡顿掉帧、调节功耗/风扇/刷新率/悬浮窗与任务管理器。");
		sb.AppendLine("---");
		sb.AppendLine();
		sb.AppendLine("# MaxTool 本机控制技能（AI Skill）");
		sb.AppendLine();
		sb.AppendLine("> 本文件不含任何访问密钥（安全红线）。连接密钥仅通过 MaxTool 界面「复制 MCP 配置」手动粘贴到你的 AI 客户端配置中。");
		sb.AppendLine();
		sb.AppendLine("## 连接信息");
		sb.AppendLine($"- MCP 地址：`http://127.0.0.1:{port}/mcp`（仅监听本机回环）");
		sb.AppendLine($"- 当前权限档位：`{perm}`（共开放 {allowedTools.Count} 个工具）");
		sb.AppendLine("- 认证方式：`Authorization: Bearer <在 MaxTool 复制的本机密钥>`");
		sb.AppendLine();
		sb.AppendLine("## 典型组合拳剧本");
		sb.AppendLine("1. **排查卡顿与掉帧**：先调 `get_status` → `get_recent_spikes` → `list_processes(top=20, sort=\"cpu\")`，用大白话定位是温度降频、功耗撞墙还是后台进程吃满，不要直接杀进程。");
		sb.AppendLine("2. **一键游戏满血**：先读 `get_status` 记录当前档位，再按用户确认调 `set_tdp`、`set_cpu_boost(mode=\"aggressive\")`、`set_fan_mode(mode=\"curve\" 或 \"max\")`、`set_refresh_rate`。");
		sb.AppendLine("3. **一键静音省电**：调 `set_steady_eco(mode=\"auto\")`、`set_cpu_boost(mode=\"off\")`、降低 `set_tdp` 与 `set_brightness`，风扇切回 `curve`（或携 `fanLease` 切 `auto`）。");
		sb.AppendLine("4. **硬件与电池体检**：组合调用 `get_status`、`get_battery_health`、`get_egpu_status`、`list_startup_items`，总结健康度与异常项。");
		sb.AppendLine("5. **文件被占用排查**：调用 `check_file_locks(path=\"目标路径\")`，把占用进程名与 PID 报告给用户。");
		sb.AppendLine();
		sb.AppendLine("## 安全红线（必须遵守）");
		sb.AppendLine("- 修改功耗/风扇/进程/注册表前先说明准备改动什么和当前原值；");
		sb.AppendLine("- 切回系统自动风扇时必须先从 `get_status.fanControlLease` 读取接管编号并传入 `fanLease`；");
		sb.AppendLine("- 切换校色文件必须先调用 `list_color_profiles` 取得 `targetId` 并透传；");
		sb.AppendLine("- 涉及 `download_apply_app_update`、`regenerate_ai_token`、`reset_app_settings`、`reboot_pc` 必须先征得用户明确同意后再传 `confirm: true`；");
		sb.AppendLine("- 不得绕过反作弊保护或随意结束系统关键进程。");
		sb.AppendLine();
		sb.AppendLine("## 当前权限可用工具清单");
		sb.AppendLine("| 工具名 | 说明 |");
		sb.AppendLine("| :--- | :--- |");
		foreach (var t in allowedTools)
		{
			sb.AppendLine($"| `{t.Name}` | {t.Description.Replace("|", "｜")} |");
		}
		return sb.ToString();
	}

	public string BuildAiPromptExamplesText()
	{
		return string.Join(Environment.NewLine, new[]
		{
			"帮我检查一下最近 15 分钟为什么卡顿掉帧，顺便看看有没有后台进程在偷跑 CPU/内存。",
			"帮我切到静音省电模式：关睿频、适度降一点 TDP、开启稳态省电，并汇报改了哪些参数。",
			"准备玩大型游戏了，帮我看看当前温度和电源状态，然后给一套合适的满血调校建议。",
			"帮我做一次完整的电脑体检：电池健康、显卡坞状态、温度风扇、开机启动项有哪些异常？"
		});
	}

	public void Configure(bool enabled, string? permissionLevel, int port, string? token)
	{
		string normPerm = NormalizePermissionLevel(permissionLevel);
		int normPort = NormalizePort(port);
		string normToken = (token ?? string.Empty).Trim();

		lock (_gate)
		{
			bool needRestart = _enabled != enabled || _port != normPort || (enabled && !_listening);
			_enabled = enabled;
			_permissionLevel = normPerm;
			_port = normPort;
			_token = normToken;

			if (!enabled)
			{
				StopLocked();
				_lastError = string.Empty;
				return;
			}
			if (needRestart)
			{
				StartLocked(normPort);
			}
		}
	}

	private void StartLocked(int port)
	{
		StopLocked();
		try
		{
			var listener = new TcpListener(IPAddress.Loopback, port);
			listener.Start(32);
			var cts = new CancellationTokenSource();
			_listener = listener;
			_cts = cts;
			_listening = true;
			_lastError = string.Empty;
			CancellationToken token = cts.Token;
			_acceptTask = Task.Run(() => AcceptLoopAsync(listener, token));
			_log($"[ai-api] 已启动本地监听 http://127.0.0.1:{port}/mcp (perm={_permissionLevel})");
		}
		catch (Exception ex)
		{
			_listening = false;
			_lastError = ex.Message;
			_log($"[ai-api] 启动监听失败 (port={port}): {ex.Message}");
		}
	}

	private void StopLocked()
	{
		try { _cts?.Cancel(); } catch { }
		try { _listener?.Stop(); } catch { }
		_listener = null;
		_cts?.Dispose();
		_cts = null;
		_acceptTask = null;
		_listening = false;
	}

	private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
	{
		while (!ct.IsCancellationRequested)
		{
			TcpClient? client = null;
			try
			{
				client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
				if (!_connectionBudget.Wait(0))
				{
					client.Dispose();
					continue;
				}
				TcpClient accepted = client;
				client = null;
				// 不把服务取消令牌交给Task.Run的调度门，保证finally一定释放已经占用的预算。
				_ = Task.Run(async () =>
				{
					try { await HandleClientAsync(accepted, ct).ConfigureAwait(false); }
					catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or IOException or SocketException or InvalidOperationException) { }
					finally { accepted.Dispose(); _connectionBudget.Release(); }
				});
			}
			catch (OperationCanceledException)
			{
				break;
			}
			catch (ObjectDisposedException)
			{
				break;
			}
			catch
			{
				client?.Dispose();
			}
		}
	}

	private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
	{
		using (client)
		using (ct.Register(() => { try { client.Dispose(); } catch { } }))
		{
			if (ct.IsCancellationRequested) return;
			client.ReceiveTimeout = 5000;
			client.SendTimeout = 5000;
			using NetworkStream stream = client.GetStream();
			try
			{
				var req = await ReadWithDeadlineAsync(stream, RequestReadDeadline, ct).ConfigureAwait(false);
				if (req == null)
				{
					return;
				}

				if (req.Method == "OPTIONS")
				{
					await WriteResponseAsync(stream, 204, "No Content", "application/json", Array.Empty<byte>(), ct).ConfigureAwait(false);
					return;
				}

				string path = req.Path;
				if (req.Method == "GET" && path == "/api/v1/health")
				{
					await WriteJsonAsync(stream, 200, "OK", new
					{
						ok = true,
						listening = _listening,
						version = _versionProvider(),
						port = _port,
						permissionLevel = _permissionLevel
					}, ct).ConfigureAwait(false);
					return;
				}

				if (!IsAuthorized(req.Headers))
				{
					await WriteJsonAsync(stream, 401, "Unauthorized", new { ok = false, error = "缺少或无效的 AI 接口密钥" }, ct).ConfigureAwait(false);
					return;
				}

				if (path == "/mcp" && req.Method == "POST")
				{
					await HandleMcpAsync(stream, req.Body, ct).ConfigureAwait(false);
					return;
				}

				if (req.Method == "GET" && path == "/api/v1/status")
				{
					ct.ThrowIfCancellationRequested();
					AiApiCallResult res = await ExecuteToolCheckedAsync("get_status", EmptyObjectElement()).ConfigureAwait(false);
					await WriteJsonAsync(stream, res.StatusCode, res.Ok ? "OK" : "Error", new { ok = res.Ok, data = res.Data, error = res.Error }, ct).ConfigureAwait(false);
					return;
				}

				if (req.Method == "GET" && path == "/api/v1/processes")
				{
					int top = ParseQueryInt(req.Query, "top", 30, 1, 100);
					string sort = ParseQueryStr(req.Query, "sort", "cpu");
					using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize(new { top, sort }));
					ct.ThrowIfCancellationRequested();
					AiApiCallResult res = await ExecuteToolCheckedAsync("list_processes", doc.RootElement.Clone()).ConfigureAwait(false);
					await WriteJsonAsync(stream, res.StatusCode, res.Ok ? "OK" : "Error", new { ok = res.Ok, data = res.Data, error = res.Error }, ct).ConfigureAwait(false);
					return;
				}

				if (req.Method == "GET" && path == "/api/v1/spikes")
				{
					ct.ThrowIfCancellationRequested();
					AiApiCallResult res = await ExecuteToolCheckedAsync("get_recent_spikes", EmptyObjectElement()).ConfigureAwait(false);
					await WriteJsonAsync(stream, res.StatusCode, res.Ok ? "OK" : "Error", new { ok = res.Ok, data = res.Data, error = res.Error }, ct).ConfigureAwait(false);
					return;
				}

				if (req.Method == "POST" && path == "/api/v1/action")
				{
					string bodyStr = Encoding.UTF8.GetString(req.Body);
					using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(bodyStr) ? "{}" : bodyStr);
					string tool = doc.RootElement.TryGetProperty("tool", out var tEl) ? (tEl.GetString() ?? "") : "";
					JsonElement args = doc.RootElement.TryGetProperty("args", out var aEl) ? aEl.Clone() : EmptyObjectElement();
					ct.ThrowIfCancellationRequested();
					AiApiCallResult res = await ExecuteToolCheckedAsync(tool, args).ConfigureAwait(false);
					await WriteJsonAsync(stream, res.StatusCode, res.Ok ? "OK" : (res.StatusCode == 403 ? "Forbidden" : "Bad Request"), new { ok = res.Ok, data = res.Data, error = res.Error }, ct).ConfigureAwait(false);
					return;
				}

				await WriteJsonAsync(stream, 404, "Not Found", new { ok = false, error = "未知端点: " + path }, ct).ConfigureAwait(false);
			}
			catch (OperationCanceledException) { /* 请求过期或服务停止，不再等待客户端接收错误响应。 */ }
			catch (ObjectDisposedException) { }
			catch (Exception ex)
			{
				try
				{
					await WriteJsonAsync(stream, 500, "Internal Server Error", new { ok = false, error = ex.Message }, ct).ConfigureAwait(false);
				}
				catch
				{
				}
			}
		}
	}

	private async Task HandleMcpAsync(NetworkStream stream, byte[] body, CancellationToken ct)
	{
		string raw = Encoding.UTF8.GetString(body);
		using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(raw) ? "{}" : raw);
		JsonElement root = doc.RootElement;
		string method = root.TryGetProperty("method", out var mEl) ? (mEl.GetString() ?? "") : "";
		object? id = null;
		if (root.TryGetProperty("id", out var idEl))
		{
			id = idEl.ValueKind switch
			{
				JsonValueKind.Number => idEl.GetInt64(),
				JsonValueKind.String => idEl.GetString(),
				_ => null
			};
		}

		if (method == "notifications/initialized")
		{
			await WriteResponseAsync(stream, 202, "Accepted", "application/json", Array.Empty<byte>(), ct).ConfigureAwait(false);
			return;
		}
		if (method == "ping")
		{
			await WriteJsonAsync(stream, 200, "OK", new { jsonrpc = "2.0", id, result = new { } }, ct).ConfigureAwait(false);
			return;
		}
		if (method == "initialize")
		{
			await WriteJsonAsync(stream, 200, "OK", new
			{
				jsonrpc = "2.0",
				id,
				result = new
				{
					protocolVersion = "2024-11-05",
					serverInfo = new { name = "maxtool", version = _versionProvider() },
					capabilities = new { tools = new { } }
				}
			}, ct).ConfigureAwait(false);
			return;
		}
		if (method == "tools/list")
		{
			string perm = _permissionLevel;
			var tools = ToolCatalog
				.Where(t => IsAllowed(t.MinPermission, perm))
				.Select(t => new { name = t.Name, description = t.Description, inputSchema = t.InputSchema })
				.ToArray();
			await WriteJsonAsync(stream, 200, "OK", new { jsonrpc = "2.0", id, result = new { tools } }, ct).ConfigureAwait(false);
			return;
		}
		if (method == "tools/call")
		{
			JsonElement p = root.TryGetProperty("params", out var pEl) ? pEl : EmptyObjectElement();
			string name = p.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
			JsonElement args = p.TryGetProperty("arguments", out var aEl) ? aEl.Clone() : EmptyObjectElement();
			ct.ThrowIfCancellationRequested();
					AiApiCallResult res = await ExecuteToolCheckedAsync(name, args).ConfigureAwait(false);
			string text = JsonSerializer.Serialize(new { ok = res.Ok, data = res.Data, error = res.Error }, JsonOpts);
			await WriteJsonAsync(stream, 200, "OK", new
			{
				jsonrpc = "2.0",
				id,
				result = new
				{
					isError = !res.Ok,
					content = new[] { new { type = "text", text } }
				}
			}, ct).ConfigureAwait(false);
			return;
		}

		await WriteJsonAsync(stream, 200, "OK", new
		{
			jsonrpc = "2.0",
			id,
			error = new { code = -32601, message = "Method not found: " + method }
		}, ct).ConfigureAwait(false);
	}

	private static readonly Dictionary<string, JsonElement> CompiledSchemas = ToolCatalog.ToDictionary(
		t => t.Name,
		t => JsonSerializer.SerializeToElement(t.InputSchema),
		StringComparer.OrdinalIgnoreCase);

	public static bool ValidateToolArguments(string toolName, JsonElement args, out string? error)
	{
		error = null;
		if (!CompiledSchemas.TryGetValue(toolName, out JsonElement schema) || schema.ValueKind != JsonValueKind.Object)
		{
			return true;
		}
		if (args.ValueKind != JsonValueKind.Object)
		{
			if (schema.TryGetProperty("required", out JsonElement reqOnly) && reqOnly.ValueKind == JsonValueKind.Array && reqOnly.GetArrayLength() > 0)
			{
				error = "请求参数必须为 JSON 对象";
				return false;
			}
			return true;
		}
		if (schema.TryGetProperty("required", out JsonElement requiredEl) && requiredEl.ValueKind == JsonValueKind.Array)
		{
			foreach (JsonElement r in requiredEl.EnumerateArray())
			{
				string? reqKey = r.GetString();
				if (string.IsNullOrEmpty(reqKey)) continue;
				if (!args.TryGetProperty(reqKey, out JsonElement val) || val.ValueKind == JsonValueKind.Null || val.ValueKind == JsonValueKind.Undefined)
				{
					error = $"缺少必填字段 '{reqKey}'";
					return false;
				}
			}
		}
		if (schema.TryGetProperty("properties", out JsonElement propsEl) && propsEl.ValueKind == JsonValueKind.Object)
		{
			foreach (JsonProperty argProp in args.EnumerateObject())
			{
				if (!propsEl.TryGetProperty(argProp.Name, out JsonElement propSchema) || propSchema.ValueKind != JsonValueKind.Object)
				{
					continue;
				}
				JsonElement val = argProp.Value;
				if (val.ValueKind == JsonValueKind.Null || val.ValueKind == JsonValueKind.Undefined)
				{
					error = $"字段 '{argProp.Name}' 不能为空";
					return false;
				}
				if (propSchema.TryGetProperty("type", out JsonElement typeEl) && typeEl.ValueKind == JsonValueKind.String)
				{
					string expectedType = typeEl.GetString() ?? "";
					bool typeOk = expectedType switch
					{
						"integer" => val.ValueKind == JsonValueKind.Number && (val.TryGetInt64(out _) || val.TryGetUInt64(out _)),
						"number" => val.ValueKind == JsonValueKind.Number,
						"boolean" => val.ValueKind == JsonValueKind.True || val.ValueKind == JsonValueKind.False,
						"string" => val.ValueKind == JsonValueKind.String,
						"array" => val.ValueKind == JsonValueKind.Array,
						"object" => val.ValueKind == JsonValueKind.Object,
						_ => true
					};
					if (!typeOk)
					{
						error = $"字段 '{argProp.Name}' 类型不符（要求 {expectedType}）";
						return false;
					}
				}
				if (propSchema.TryGetProperty("enum", out JsonElement enumEl) && enumEl.ValueKind == JsonValueKind.Array && val.ValueKind == JsonValueKind.String)
				{
					string raw = (val.GetString() ?? "").Trim();
					bool hit = false;
					foreach (JsonElement ev in enumEl.EnumerateArray())
					{
						if (ev.ValueKind == JsonValueKind.String && string.Equals(ev.GetString(), raw, StringComparison.OrdinalIgnoreCase))
						{
							hit = true;
							break;
						}
					}
					if (!hit)
					{
						error = $"字段 '{argProp.Name}' 取值 '{raw}' 不在允许范围内";
						return false;
					}
				}
			}
		}
		return true;
	}

	public async Task<AiApiCallResult> ExecuteToolCheckedAsync(string toolName, JsonElement args)
	{
		AiApiToolDef? def = ToolCatalog.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
		if (def == null)
		{
			return new AiApiCallResult(false, new { }, "未知工具: " + toolName, 404);
		}
		string perm = _permissionLevel;
		if (!IsAllowed(def.MinPermission, perm))
		{
			return new AiApiCallResult(false, new { }, $"权限不足：工具 {def.Name} 需要「{def.MinPermission}」权限，当前为「{perm}」", 403);
		}
		if (!ValidateToolArguments(def.Name, args, out string? argErr))
		{
			return new AiApiCallResult(false, new { }, "参数校验失败：" + argErr, 400);
		}
		return await _toolHandler(def.Name, args).ConfigureAwait(false);
	}

	private static bool IsAllowed(string required, string current)
	{
		return PermissionRank(current) >= PermissionRank(required);
	}

	private static int PermissionRank(string level)
	{
		return level switch
		{
			"full" => 3,
			"tune" => 2,
			_ => 1
		};
	}

	private bool IsAuthorized(Dictionary<string, string> headers)
	{
		string expected = _token;
		if (string.IsNullOrEmpty(expected))
		{
			return false;
		}
		string provided = string.Empty;
		if (headers.TryGetValue("authorization", out string? auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
		{
			provided = auth.Substring(7).Trim();
		}
		else if (headers.TryGetValue("x-maxtool-token", out string? xTok))
		{
			provided = xTok.Trim();
		}
		if (string.IsNullOrEmpty(provided))
		{
			return false;
		}
		byte[] a = Encoding.UTF8.GetBytes(expected);
		byte[] b = Encoding.UTF8.GetBytes(provided);
		return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
	}

	private sealed record ParsedHttpRequest(string Method, string Path, string Query, Dictionary<string, string> Headers, byte[] Body);

	private static async Task<ParsedHttpRequest?> ReadWithDeadlineAsync(Stream stream, TimeSpan timeout, CancellationToken ct)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		deadline.CancelAfter(timeout);
		return await ReadHttpRequestAsync(stream, deadline.Token).ConfigureAwait(false);
	}

	private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(Stream stream, CancellationToken ct)
	{
		using var ms = new MemoryStream();
		byte[] buf = new byte[4096];
		int headerEnd = -1;
		while (headerEnd < 0)
		{
			if (ms.Length > MaxHeaderBytes) return null;
			int read = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct).ConfigureAwait(false);
			if (read <= 0) return null;
			ms.Write(buf, 0, read);
			byte[] data = ms.ToArray();
			headerEnd = IndexOfHeaderEnd(data);
		}
		byte[] all = ms.ToArray();
		string headText = Encoding.ASCII.GetString(all, 0, headerEnd);
		string[] lines = headText.Split(new[] { "\r\n" }, StringSplitOptions.None);
		if (lines.Length == 0) return null;
		string[] start = lines[0].Split(' ', 3);
		if (start.Length < 2) return null;
		string method = start[0].Trim().ToUpperInvariant();
		string rawTarget = start[1].Trim();
		string path = rawTarget;
		string query = string.Empty;
		int qIdx = rawTarget.IndexOf('?');
		if (qIdx >= 0)
		{
			path = rawTarget.Substring(0, qIdx);
			query = rawTarget.Substring(qIdx + 1);
		}
		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		for (int i = 1; i < lines.Length; i++)
		{
			int colon = lines[i].IndexOf(':');
			if (colon > 0)
			{
				headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
			}
		}
		int contentLen = 0;
		if (headers.TryGetValue("content-length", out string? clStr))
		{
			int.TryParse(clStr, out contentLen);
		}
		if (contentLen < 0 || contentLen > MaxBodyBytes) return null;

		int bodyOffset = headerEnd + 4;
		int already = Math.Max(0, all.Length - bodyOffset);
		byte[] body = new byte[contentLen];
		if (contentLen > 0)
		{
			int copyNow = Math.Min(already, contentLen);
			if (copyNow > 0) Buffer.BlockCopy(all, bodyOffset, body, 0, copyNow);
			int total = copyNow;
			while (total < contentLen)
			{
				int r = await stream.ReadAsync(body.AsMemory(total, contentLen - total), ct).ConfigureAwait(false);
				if (r <= 0) return null;
				total += r;
			}
		}
		return new ParsedHttpRequest(method, path, query, headers, body);
	}

	private static int IndexOfHeaderEnd(byte[] data)
	{
		for (int i = 0; i <= data.Length - 4; i++)
		{
			if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10)
			{
				return i;
			}
		}
		return -1;
	}

	private static async Task WriteJsonAsync(NetworkStream stream, int code, string status, object body, CancellationToken ct)
	{
		byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(body, JsonOpts));
		await WriteResponseAsync(stream, code, status, "application/json; charset=utf-8", bytes, ct).ConfigureAwait(false);
	}

	private static async Task WriteResponseAsync(NetworkStream stream, int code, string status, string contentType, byte[] body, CancellationToken ct)
	{
		using var writeDeadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
		writeDeadline.CancelAfter(ResponseWriteDeadline);
		CancellationToken writeToken = writeDeadline.Token;
		string head =
			$"HTTP/1.1 {code} {status}\r\n" +
			$"Content-Type: {contentType}\r\n" +
			$"Content-Length: {body.Length}\r\n" +
			"Connection: close\r\n" +
			"Cache-Control: no-store\r\n\r\n";
		byte[] headBytes = Encoding.ASCII.GetBytes(head);
		await stream.WriteAsync(headBytes.AsMemory(0, headBytes.Length), writeToken).ConfigureAwait(false);
		if (body.Length > 0)
		{
			await stream.WriteAsync(body.AsMemory(0, body.Length), writeToken).ConfigureAwait(false);
		}
		await stream.FlushAsync(writeToken).ConfigureAwait(false);
	}

	private static int ParseQueryInt(string query, string key, int def, int min, int max)
	{
		string s = ParseQueryStr(query, key, string.Empty);
		return int.TryParse(s, out int v) ? Math.Clamp(v, min, max) : def;
	}

	private static string ParseQueryStr(string query, string key, string def)
	{
		if (string.IsNullOrEmpty(query)) return def;
		foreach (string part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
		{
			int eq = part.IndexOf('=');
			if (eq > 0 && string.Equals(part.Substring(0, eq), key, StringComparison.OrdinalIgnoreCase))
			{
				return Uri.UnescapeDataString(part.Substring(eq + 1));
			}
		}
		return def;
	}

	private static object EmptySchema() => new { type = "object", properties = new { } };

	private static JsonElement EmptyObjectElement()
	{
		using JsonDocument doc = JsonDocument.Parse("{}");
		return doc.RootElement.Clone();
	}

	public void Dispose()
	{
		lock (_gate)
		{
			StopLocked();
		}
	}
}
