using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.Win32;

namespace MaxTool.App.Native;

public sealed class WindowsOptimizeService
{
	private sealed record PairLine(string Id, string Name, string From, string To, bool Same);

	private sealed record PairBatch(View Ac, View Dc, int Index, string Goal, string Signature, PairLine[] Items, Move[] Changes);

	private sealed record PairResult(bool Ok, string Message, string[] Restored, string[] Retained)
	{
		internal static PairResult Failed(string text)
		{
			return new PairResult(Ok: false, text, Array.Empty<string>(), Array.Empty<string>());
		}
	}

	private sealed record PairAuditSlot(string Id, uint? Prior, uint? Requested, string Stage, uint? Readback, uint? Final, bool Restored = false);

	private sealed record CuratedSpec(string Id, string Name, string Group, string Badge, string Summary, string[] Tags, PreferenceValue[] Items);

	private sealed record Batch(string Signature, int Total, int Same, int Skip, Move[] Moves, string[] Skipped, PairBatch? Pair);

	private sealed record Context(PreferenceDesktop Desktop, PreferenceBook Book, PreferenceLegacy Legacy, int Generation);

	private sealed record View(WindowsOptimizeCatalog.Setting Setting, PreferenceReading Read, PreferenceReceipt? Claim, string Proof, string? Block, string? Note, bool Apply, bool Undo);

	private sealed record Move(string Id, int Index, bool Restore, string Prior, string Target, string Proof, string From, string To);

	private sealed record Lease(string Token, long Deadline, int Generation, PreferenceDesktop Desktop, Move[] Changes, string? PresetProof);

	private static readonly IReadOnlyDictionary<string, string> PairPartners = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["power.pcie-link.plugged"] = "power.pcie-link.battery",
		["power.usb-suspend.plugged"] = "power.usb-suspend.battery",
		["power.desktop-slideshow.plugged"] = "power.desktop-slideshow.battery",
		["power.video-bias.plugged"] = "power.video-bias.battery",
		["power.legacy-energy-saver.plugged"] = "power.legacy-energy-saver.battery",
		["power.low-battery-warning.plugged"] = "power.low-battery-warning.battery",
		["power.wifi-power-saving.plugged"] = "power.wifi-power-saving.battery"
	};

	private const string Personal = "current";

	private const string RecBalanced = "rec-handheld-balanced";

	private const string RecGaming = "rec-gaming-extreme";

	private const string RecBattery = "rec-battery-saver";

	private const string RecClean = "rec-clean-minimal";

	private const string WinDefault = "windows-default";

	private const string Undo = "system-default";

	private const string Suggested = "recommended";

	private const string OverlayEff = "overlay:961cc777-2547-4f9d-8174-7d86181b8a7a";

	private const string OverlayBal = "overlay:00000000-0000-0000-0000-000000000000";

	private const string OverlayPerf = "overlay:ded574b5-45a0-4f42-8737-46345c09c238";

	private static readonly CuratedSpec[] CuratedSpecs = new CuratedSpec[5]
	{
		new CuratedSpec("rec-handheld-balanced", "掌机均衡主力", "recommended", "主力推荐", "日常和玩游戏最省心：去广告推送、开前台响应优化、电池 5 分钟灭屏 / 15 分钟睡眠 / 30 分钟转休眠。", new string[3] { "去广告推荐", "响应优化", "放包保护" }, new PreferenceValue[27]
		{
			new PreferenceValue("privacy.content-delivery-allowed", "0"),
			new PreferenceValue("privacy.subscribed-content", "0"),
			new PreferenceValue("privacy.oem-preinstalled-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps", "0"),
			new PreferenceValue("privacy.silent-installed-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps-history", "0"),
			new PreferenceValue("privacy.timeline-suggestions", "0"),
			new PreferenceValue("privacy.share-app-suggestions", "0"),
			new PreferenceValue("alerts.pane-suggestions", "0"),
			new PreferenceValue("alerts.windows-tips-legacy", "0"),
			new PreferenceValue("start.suggested-content", "0"),
			new PreferenceValue("explorer.show-file-ext", "1"),
			new PreferenceValue("taskbar.end-task-menu", "1"),
			new PreferenceValue("taskbar.copilot-button", "0"),
			new PreferenceValue("menu.open-delay", "100"),
			new PreferenceValue("gaming.directx-flip-model", "1"),
			new PreferenceValue("gaming.network-throttling", "4294967295"),
			new PreferenceValue("power.power-throttling", "1"),
			new PreferenceValue("gaming.gamebar-onboarding", "0"),
			new PreferenceValue("machine.cpu.foreground-quantum", "38"),
			new PreferenceValue("machine.mmcss.responsiveness", "10"),
			new PreferenceValue("native.power.active-plan", "overlay:00000000-0000-0000-0000-000000000000"),
			new PreferenceValue("power.pcie-link.plugged", "0"),
			new PreferenceValue("power.usb-suspend.plugged", "0"),
			new PreferenceValue("power.display-idle.battery", "300"),
			new PreferenceValue("power.sleep-idle.battery", "900"),
			new PreferenceValue("power.hibernate-idle.battery", "1800")
		}),
		new CuratedSpec("rec-gaming-extreme", "电竞满血低延迟", "recommended", "游戏满血", "适合插电或外接独显打 3A / 竞技：切最佳性能、关闭链路节能、减少动效与后台诊断任务。", new string[3] { "最佳性能", "低延迟调度", "精简动效" }, new PreferenceValue[32]
		{
			new PreferenceValue("native.power.active-plan", "overlay:ded574b5-45a0-4f42-8737-46345c09c238"),
			new PreferenceValue("power.pcie-link.plugged", "0"),
			new PreferenceValue("power.pcie-link.battery", "0"),
			new PreferenceValue("power.usb-suspend.plugged", "0"),
			new PreferenceValue("power.usb-suspend.battery", "0"),
			new PreferenceValue("power.usb3-link.plugged", "0"),
			new PreferenceValue("power.wifi-power-saving.plugged", "0"),
			new PreferenceValue("power.system-cooling.plugged", "1"),
			new PreferenceValue("power.power-throttling", "1"),
			new PreferenceValue("machine.cpu.foreground-quantum", "38"),
			new PreferenceValue("machine.mmcss.responsiveness", "10"),
			new PreferenceValue("machine.mmcss.games-priority", "6"),
			new PreferenceValue("machine.mmcss.games-category", "High"),
			new PreferenceValue("gaming.directx-flip-model", "1"),
			new PreferenceValue("gaming.network-throttling", "4294967295"),
			new PreferenceValue("gaming.gamebar-onboarding", "0"),
			new PreferenceValue("window.transition-min-restore", "0"),
			new PreferenceValue("native.ui.menu-animation", "0"),
			new PreferenceValue("menu.selection-fade", "0"),
			new PreferenceValue("window.combo-animation", "0"),
			new PreferenceValue("window.tooltip-animation", "0"),
			new PreferenceValue("taskbar.animations", "0"),
			new PreferenceValue("menu.open-delay", "0"),
			new PreferenceValue("privacy.content-delivery-allowed", "0"),
			new PreferenceValue("privacy.silent-installed-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps", "0"),
			new PreferenceValue("task.ceip-consolidator", "0"),
			new PreferenceValue("task.usb-ceip", "0"),
			new PreferenceValue("task.disk-diagnostic", "0"),
			new PreferenceValue("task.feedback-dmclient", "0"),
			new PreferenceValue("task.error-reporting-queue", "0"),
			new PreferenceValue("task.mare-backup", "0")
		}),
		new CuratedSpec("rec-battery-saver", "掌机长续航静音", "recommended", "省电出门", "适合出门通勤、办公看视频：切最佳能效、开启链路与无线节电、被动散热优先、减动效减后台。", new string[3] { "最佳能效", "电池更耐用", "安静低温" }, new PreferenceValue[24]
		{
			new PreferenceValue("native.power.active-plan", "overlay:961cc777-2547-4f9d-8174-7d86181b8a7a"),
			new PreferenceValue("power.display-idle.battery", "180"),
			new PreferenceValue("power.sleep-idle.battery", "600"),
			new PreferenceValue("power.hibernate-idle.battery", "1800"),
			new PreferenceValue("power.pcie-link.battery", "2"),
			new PreferenceValue("power.usb-suspend.battery", "1"),
			new PreferenceValue("power.usb3-link.battery", "3"),
			new PreferenceValue("power.wifi-power-saving.battery", "3"),
			new PreferenceValue("power.video-bias.battery", "0"),
			new PreferenceValue("power.video-playback.battery", "2"),
			new PreferenceValue("power.system-cooling.battery", "0"),
			new PreferenceValue("power.power-throttling", "absent"),
			new PreferenceValue("window.transition-min-restore", "0"),
			new PreferenceValue("native.ui.menu-animation", "0"),
			new PreferenceValue("taskbar.animations", "0"),
			new PreferenceValue("privacy.content-delivery-allowed", "0"),
			new PreferenceValue("privacy.silent-installed-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps", "0"),
			new PreferenceValue("privacy.oem-preinstalled-apps", "0"),
			new PreferenceValue("task.ceip-consolidator", "0"),
			new PreferenceValue("task.usb-ceip", "0"),
			new PreferenceValue("task.disk-diagnostic", "0"),
			new PreferenceValue("task.feedback-dmclient", "0"),
			new PreferenceValue("task.error-reporting-queue", "0")
		}),
		new CuratedSpec("rec-clean-minimal", "极简纯净去广告", "recommended", "干净无广", "不动电源和游戏底层，只清理系统广告、推广推荐、多余 Copilot/Recall 按钮，并显示扩展名与结束任务。", new string[3] { "零电源改动", "清理推广", "效率小优化" }, new PreferenceValue[21]
		{
			new PreferenceValue("privacy.content-delivery-allowed", "0"),
			new PreferenceValue("privacy.subscribed-content", "0"),
			new PreferenceValue("privacy.feature-management", "0"),
			new PreferenceValue("privacy.oem-preinstalled-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps", "0"),
			new PreferenceValue("privacy.silent-installed-apps", "0"),
			new PreferenceValue("privacy.preinstalled-apps-history", "0"),
			new PreferenceValue("privacy.timeline-suggestions", "0"),
			new PreferenceValue("privacy.share-app-suggestions", "0"),
			new PreferenceValue("privacy.account-notifications", "0"),
			new PreferenceValue("privacy.store-search-suggestions-legacy", "0"),
			new PreferenceValue("alerts.pane-suggestions", "0"),
			new PreferenceValue("alerts.windows-tips-legacy", "0"),
			new PreferenceValue("start.suggested-content", "0"),
			new PreferenceValue("taskbar.copilot-button", "0"),
			new PreferenceValue("taskbar.copilot-pwa-pin", "0"),
			new PreferenceValue("taskbar.copilot-companion", "0"),
			new PreferenceValue("taskbar.recall-pin", "0"),
			new PreferenceValue("taskbar.end-task-menu", "1"),
			new PreferenceValue("explorer.show-file-ext", "1"),
			new PreferenceValue("gaming.gamebar-onboarding", "0")
		}),
		new CuratedSpec("windows-default", "Windows 原厂默认", "recovery", "出厂基准", "将以上推荐方案涉及的动效、电源模式、调度、资源管理器、任务栏及常见隐私/任务项恢复为 Win11 标准默认值。", new string[2] { "标准默认", "排查还原" }, new PreferenceValue[39]
		{
			new PreferenceValue("native.power.active-plan", "overlay:00000000-0000-0000-0000-000000000000"),
			new PreferenceValue("window.transition-min-restore", "1"),
			new PreferenceValue("native.ui.menu-animation", "1"),
			new PreferenceValue("menu.selection-fade", "1"),
			new PreferenceValue("window.combo-animation", "1"),
			new PreferenceValue("window.tooltip-animation", "1"),
			new PreferenceValue("taskbar.animations", "1"),
			new PreferenceValue("menu.open-delay", "400"),
			new PreferenceValue("window.snap", "1"),
			new PreferenceValue("power.pcie-link.plugged", "1"),
			new PreferenceValue("power.pcie-link.battery", "2"),
			new PreferenceValue("power.usb-suspend.plugged", "1"),
			new PreferenceValue("power.usb-suspend.battery", "1"),
			new PreferenceValue("power.usb3-link.plugged", "0"),
			new PreferenceValue("power.usb3-link.battery", "2"),
			new PreferenceValue("power.wifi-power-saving.plugged", "0"),
			new PreferenceValue("power.wifi-power-saving.battery", "2"),
			new PreferenceValue("power.system-cooling.plugged", "1"),
			new PreferenceValue("power.system-cooling.battery", "0"),
			new PreferenceValue("power.power-throttling", "absent"),
			new PreferenceValue("gaming.network-throttling", "10"),
			new PreferenceValue("gaming.directx-flip-model", "1"),
			new PreferenceValue("machine.mmcss.responsiveness", "20"),
			new PreferenceValue("machine.mmcss.games-priority", "2"),
			new PreferenceValue("machine.mmcss.games-category", "Medium"),
			new PreferenceValue("explorer.show-file-ext", "0"),
			new PreferenceValue("explorer.shortcut-arrow", "absent"),
			new PreferenceValue("taskbar.copilot-button", "unset"),
			new PreferenceValue("privacy.content-delivery-allowed", "1"),
			new PreferenceValue("privacy.subscribed-content", "1"),
			new PreferenceValue("privacy.oem-preinstalled-apps", "1"),
			new PreferenceValue("privacy.preinstalled-apps", "1"),
			new PreferenceValue("privacy.silent-installed-apps", "1"),
			new PreferenceValue("task.ceip-consolidator", "1"),
			new PreferenceValue("task.usb-ceip", "1"),
			new PreferenceValue("task.disk-diagnostic", "1"),
			new PreferenceValue("task.feedback-dmclient", "1"),
			new PreferenceValue("task.error-reporting-queue", "1"),
			new PreferenceValue("task.mare-backup", "1")
		})
	};

	private readonly IWindowsPreferenceHost _host;

	private readonly WindowsOptimizeStore _store;

	private readonly WindowsOptimizeStore? _machineStore;

	private readonly Func<long> _now;

	private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

	private readonly Dictionary<string, Lease> _leases = new Dictionary<string, Lease>(StringComparer.Ordinal);

	private int _busy;

	private int _generation;

	private readonly bool _isolated;

	internal Func<bool>? PowerPlanInUse { get; set; }

	internal object PowerPlanGate { get; set; } = new object();


	private PairBatch? InspectPair(Context context, string acId, int index, bool includeUnchanged = false)
	{
		if (!PairPartners.TryGetValue(acId, out string? value))
		{
			return null;
		}
		WindowsOptimizeCatalog.Setting setting = WindowsOptimizeCatalog.ById[acId];
		WindowsOptimizeCatalog.Setting dcSetting = WindowsOptimizeCatalog.ById[value];
		WindowsOptimizePower.Rule? power = setting.Power;
		string goal;
		List<Move> changes;
		List<PairLine> items;
		bool shared;
		if ((object?)power != null && !power.Battery)
		{
			WindowsOptimizePower.Rule? power2 = dcSetting.Power;
			if ((object?)power2 != null && power2.Battery && !(power.Setting != power2.Setting) && !(power.Group != power2.Group))
			{
				View view4 = Inspect(context, setting);
				View view5 = Inspect(context, dcSetting);
				if (view4.Block != null || view5.Block != null || view4.Claim != null || view5.Claim != null || index < 0 || index >= view4.Read.Options.Length || !WindowsOptimizePower.TryValue(view4.Read.Raw, out var scheme, out var number) || !WindowsOptimizePower.TryValue(view5.Read.Raw, out var scheme2, out number) || scheme != scheme2)
				{
					return null;
				}
				goal = view4.Read.Options[index].Value;
				if (!setting.Accepts(goal) || !dcSetting.Accepts(goal) || !setting.SameScope(view4.Read.Raw, goal) || !dcSetting.SameScope(view5.Read.Raw, goal))
				{
					return null;
				}
				int num = Array.FindIndex(view5.Read.Options, (WindowsOptimizeCatalog.Choice c) => c.Value == goal);
				if (num < 0)
				{
					return null;
				}
				changes = new List<Move>();
				items = new List<PairLine>();
				shared = WindowsOptimizePower.IsModernEnergySaverRaw(view4.Read.Raw);
				if (!Append(view4, index) || !Append(view5, num) || (!includeUnchanged && changes.Count == 0))
				{
					return null;
				}
				return new PairBatch(view4, view5, index, goal, Proof(new
				{
					Ac = view4.Proof,
					Dc = view5.Proof,
					Target = goal,
					index = index,
					peerIndex = num,
					Items = items
				}), items.ToArray(), changes.ToArray());
			}
		}
		return null;
		bool Append(View view3, int position)
		{
			string text = ((view3.Read.Scope == null) ? "" : (" · " + view3.Read.Scope));
			string from = view3.Setting.Display(view3.Read.Raw, view3.Read.Options) + text;
			string to = view3.Setting.Display(goal, view3.Read.Options) + text;
			bool flag = view3.Read.Raw == goal;
			items.Add(new PairLine(view3.Setting.Id, view3.Setting.Name, from, to, flag));
			if (flag)
			{
				return true;
			}
			if (shared && view3.Setting.Id == dcSetting.Id)
			{
				return true;
			}
			Move? move = Plan(view3, position, restore: false);
			if ((object?)move == null)
			{
				return false;
			}
			changes.Add(move);
			return true;
		}
	}

	private static string PairKey(string id)
	{
		return "power-pair:" + id;
	}

	private object PreviewPowerPair(string id, int index, string observation, string peerObservation)
	{
		string id2 = id;
		string observation2 = observation;
		string peerObservation2 = peerObservation;
		return Run(delegate
		{
			if (!PairPartners.ContainsKey(id2))
			{
				return Error("本项不能同时设置两种供电方式。");
			}
			Context context = Inspect();
			PairBatch? pairBatch = InspectPair(context, id2, index);
			return ((object?)pairBatch != null && !(pairBatch.Ac.Proof != observation2) && !(pairBatch.Dc.Proof != peerObservation2)) ? new
			{
				ok = true,
				id = id2,
				index = index,
				paired = true,
				restore = false,
				name = "同时设定插电和电池",
				token = Offer(PairKey(id2), context, pairBatch.Changes, pairBatch.Signature),
				items = pairBatch.Items.Select((PairLine p) => new
				{
					id = p.Id,
					name = p.Name,
					from = p.From,
					to = p.To,
					same = p.Same
				}).ToArray()
			} : Error("请刷新后核对两种供电方式。当前档位需同时适用，且没有未处理的还原记录。");
		});
	}

	private object ApplyPowerPair(string id, int index, string token)
	{
		string id2 = id;
		string token2 = token;
		return Run(delegate
		{
			if (PairPartners.ContainsKey(id2))
			{
				Lease? lease = Consume(PairKey(id2), token2);
				if ((object?)lease != null)
				{
					using (_store.Acquire())
					{
						PairResult pairResult = ExecutePowerPair(lease, id2, index);
						return new
						{
							ok = pairResult.Ok,
							id = id2,
							paired = true,
							restored = pairResult.Restored,
							retained = pairResult.Retained,
							error = (pairResult.Ok ? null : pairResult.Message),
							message = pairResult.Message
						};
					}
				}
			}
			return Stale();
		});
	}

	private PairResult ExecutePowerPair(Lease lease, string id, int index)
	{
		Lease lease2 = lease;
		object powerPlanGate = PowerPlanGate;
		if (!Monitor.TryEnter(powerPlanGate))
		{
			return PairResult.Failed("稳态节能正在处理电源计划，这次没有写入。");
		}
		try
		{
			Context context = Inspect();
			PairBatch? plan = InspectPair(context, id, index);
			if (!Live(lease2) || lease2.Desktop != context.Desktop || plan == null || lease2.PresetProof != plan.Signature || !plan.Changes.SequenceEqual(lease2.Changes))
			{
				return PairResult.Failed("电源档位、账户或确认内容已变化，请刷新后重新核对。");
			}
			Guid trace = Guid.NewGuid();
			Dictionary<string, PairAuditSlot> log = new Dictionary<string, PairAuditSlot>(StringComparer.Ordinal);
			View[] array = new View[2] { plan.Ac, plan.Dc };
			foreach (View view in array)
			{
				string id2 = view.Setting.Id;
				log[id2] = new PairAuditSlot(id2, Index(view.Read.Raw), Index(plan.Goal), (view.Read.Raw == plan.Goal) ? "already-matched" : "not-issued", null, null);
			}
			bool publishAttempted = false;
			SaveLog("prepared");
			List<PreferenceReceipt> list = new List<PreferenceReceipt>();
			string? text = null;
			Move[] changes = lease2.Changes;
			foreach (Move move in changes)
			{
				try
				{
					text = CommitCore(lease2, move, stagePower: true);
					log[move.Id] = log[move.Id]with
					{
						Stage = ((text == null) ? "staged-and-read-back" : "staging-unconfirmed"),
						Readback = ReadSamePlan(move.Id)
					};
					if (text == null)
					{
						PreferenceReceipt? valueOrDefault = _store.Read(context.Desktop.Account).Claims.GetValueOrDefault(move.Id);
						if ((object?)valueOrDefault != null && valueOrDefault.Verified && !(valueOrDefault.Prior != move.Prior) && !(valueOrDefault.Target != move.Target))
						{
							list.Add(valueOrDefault);
							continue;
						}
						text = "未能核实写入后的归属记录。";
					}
				}
				catch (Exception)
				{
					text = "未能核实写入结果，已停止。";
					log[move.Id] = log[move.Id]with
					{
						Stage = "staging-unconfirmed",
						Readback = ReadSamePlan(move.Id)
					};
				}
				break;
			}
			if (text == null)
			{
				try
				{
					Context context2 = Inspect();
					if (Live(lease2) && context2.Desktop == lease2.Desktop && Match(context2, plan.Ac.Setting, plan.Goal) && Match(context2, plan.Dc.Setting, plan.Goal) && Live(lease2) && _host.Desktop() == lease2.Desktop)
					{
						publishAttempted = true;
						if (_host.PublishPowerPair(plan.Ac.Setting, plan.Dc.Setting, plan.Goal, plan.Goal, lease2.Desktop) && Live(lease2) && _host.Desktop() == lease2.Desktop)
						{
							return new PairResult(Ok: true, "已读回插电和电池档位，并一次应用到当前电源计划。实际采用由 Windows 和设备决定。" + FinishLog("published"), Array.Empty<string>(), Array.Empty<string>());
						}
						text = "两档已读回，但未能核实 Windows 应用当前电源计划。";
					}
					else
					{
						text = "最终复查发现电源计划或档位刚刚发生变化。";
					}
				}
				catch (Exception)
				{
					text = "未能读回两种供电档位。";
				}
			}
			List<string> list2 = new List<string>();
			List<string> list3 = new List<string>();
			foreach (PreferenceReceipt item in list.AsEnumerable().Reverse())
			{
				if (Compensate(lease2, item))
				{
					list3.Add(item.Id);
					log[item.Id] = log[item.Id]with
					{
						Restored = true
					};
				}
				else
				{
					list2.Add(item.Id);
				}
			}
			string text2 = ((list3.Count > 0) ? $"已将确认归属的 {list3.Count} 项恢复到操作前原值。" : "");
			if (list2.Count > 0)
			{
				text2 += $"另有 {list2.Count} 项已变化或无法核对，未强制覆盖。";
			}
			if (publishAttempted && list3.Count > 0)
			{
				bool flag = false;
				try
				{
					if (list2.Count == 0 && list3.Count == plan.Changes.Length && SameGeneration())
					{
						flag = _host.PublishPowerPair(plan.Ac.Setting, plan.Dc.Setting, plan.Ac.Read.Raw, plan.Dc.Read.Raw, lease2.Desktop) && SameGeneration();
					}
				}
				catch (Exception)
				{
				}
				if (!flag)
				{
					text2 += "方案原值已核对，但未能确认 Windows 重新采用。";
				}
			}
			string message = text + text2 + "请刷新并核对仍存在的还原记录。" + FinishLog("unconfirmed");
			return new PairResult(Ok: false, message, list3.ToArray(), list2.ToArray());
			string FinishLog(string outcome)
			{
				try
				{
					string[] array2 = log.Keys.ToArray();
					foreach (string key2 in array2)
					{
						log[key2] = log[key2]with
						{
							Final = ReadSamePlan(key2)
						};
					}
					SaveLog(outcome);
					return "";
				}
				catch (Exception)
				{
					return "这次电源操作的日志未能更新；个别还原记录仍须核对。";
				}
			}
			uint? ReadSamePlan(string key)
			{
				try
				{
					if (!SameGeneration() || _host.Desktop() != lease2.Desktop)
					{
						return null;
					}
					PreferenceReading preferenceReading = _host.Read(WindowsOptimizeCatalog.ById[key]);
					return WindowsOptimizeCatalog.ById[key].SameScope(plan.Goal, preferenceReading.Raw) ? Index(preferenceReading.Raw) : null;
				}
				catch (Exception)
				{
					return null;
				}
			}
			void SaveLog(string outcome)
			{
				_store.SavePowerPairAudit(new
				{
					transaction = trace,
					timeUtc = DateTimeOffset.UtcNow,
					outcome = outcome,
					activationRequested = publishAttempted,
					slots = log.Values
				});
			}
		}
		finally
		{
			Monitor.Exit(powerPlanGate);
		}
		bool SameGeneration()
		{
			return lease2.Generation == Volatile.Read(ref _generation);
		}
	}

	private static uint? Index(string raw)
	{
		if (!WindowsOptimizePower.TryValue(raw, out var _, out var number))
		{
			return null;
		}
		return number;
	}

	private bool Match(Context context, WindowsOptimizeCatalog.Setting row, string goal)
	{
		PreferenceReading preferenceReading = Observe(row, context.Legacy);
		if (preferenceReading.Guard == null)
		{
			return preferenceReading.Raw == goal;
		}
		return false;
	}

	private bool Compensate(Lease lease, PreferenceReceipt receipt)
	{
		try
		{
			Context context = Inspect();
			if (lease.Generation != context.Generation || context.Desktop != lease.Desktop || context.Book.Claims.GetValueOrDefault(receipt.Id) != receipt)
			{
				return false;
			}
			Move? move = Plan(Inspect(context, WindowsOptimizeCatalog.ById[receipt.Id]), -1, restore: true);
			Lease lease2 = lease with
			{
				Deadline = _now() + 90000
			};
			return move != null && CommitCore(lease2, move, stagePower: true) == null;
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static CuratedSpec? FindCurated(string id)
	{
		string id2 = id;
		if (id2 == "recommended")
		{
			id2 = "rec-handheld-balanced";
		}
		return CuratedSpecs.FirstOrDefault((CuratedSpec s) => s.Id == id2);
	}

	private static string Title(string id)
	{
		if (!(id == "current"))
		{
			if (id == "system-default")
			{
				return "撤销 MaxTool 改动";
			}
			return FindCurated(id)?.Name ?? throw new InvalidDataException();
		}
		return "我的配置";
	}

	private Context? SafeMachineContext()
	{
		if (_machineStore == null)
		{
			return null;
		}
		try
		{
			return Inspect(_machineStore);
		}
		catch (Exception)
		{
			return null;
		}
	}

	public object ListPresets()
	{
		return Run(delegate
		{
			PreferenceDesktop preferenceDesktop = _host.Desktop();
			List<object> list = new List<object>();
			try
			{
				PreferenceSet? preferenceSet = _store.Preset("current");
				int num = (((object?)preferenceSet != null) ? preferenceSet.Items.Length : 0);
				list.Add(new
				{
					id = "current",
					name = "我的配置",
					group = "personal",
					badge = ((num > 0) ? "已备份" : "待保存"),
					summary = "打包当前电脑的全部可移植设置（含外观、资源管理器、任务栏、电源档位、游戏与整机调优等）；重装系统后直接导入即可一键恢复。",
					tags = new string[3] { "全量备份", "跨重装导入导出", "自动匹配电源计划" },
					count = num,
					exists = (num > 0),
					createdAt = _store.CurrentStamp()
				});
			}
			catch (Exception)
			{
				list.Add(new
				{
					id = "current",
					name = "我的配置",
					group = "personal",
					badge = "需核查",
					summary = "记录无法读取，请保留原文件并核查。",
					tags = Array.Empty<string>(),
					count = 0,
					exists = false,
					error = "记录无法读取，请保留原文件并核查。"
				});
			}
			CuratedSpec[] curatedSpecs = CuratedSpecs;
			foreach (CuratedSpec curatedSpec in curatedSpecs)
			{
				list.Add(new
				{
					id = curatedSpec.Id,
					name = curatedSpec.Name,
					group = curatedSpec.Group,
					badge = curatedSpec.Badge,
					summary = curatedSpec.Summary,
					tags = curatedSpec.Tags,
					count = curatedSpec.Items.Length,
					exists = true,
					createdAt = (string?)null
				});
			}
			try
			{
				int count = _store.Read(preferenceDesktop.Account).Claims.Count;
				int num2 = 0;
				try
				{
					num2 = _machineStore?.Read(preferenceDesktop.Account).Claims.Count ?? 0;
				}
				catch (Exception)
				{
				}
				int num3 = count + num2;
				list.Add(new
				{
					id = "system-default",
					name = "撤销 MaxTool 改动",
					group = "recovery",
					badge = ((num3 > 0) ? $"{num3} 项可还原" : "暂无改动"),
					summary = "仅将 MaxTool 记录并核对过原值的设置还原回更改前状态，不碰你手动修改的其他系统项。",
					tags = new string[2] { "按记录回退", "含整机记录" },
					count = num3,
					exists = (num3 > 0),
					createdAt = (string?)null
				});
			}
			catch (Exception)
			{
				list.Add(new
				{
					id = "system-default",
					name = "撤销 MaxTool 改动",
					group = "recovery",
					badge = "需核查",
					summary = "记录无法读取，请保留原文件并核查。",
					tags = Array.Empty<string>(),
					count = 0,
					exists = false,
					error = "记录无法读取，请保留原文件并核查。"
				});
			}
			return new
			{
				ok = true,
				presets = list
			};
		});
	}

	public object CapturePreset(string id, string name)
	{
		string id2 = id;
		return Run(delegate
		{
			if (id2 != "current")
			{
				return Error("只能保存到「我的配置」。");
			}
			Context context = Inspect();
			Context? context2 = SafeMachineContext();
			List<PreferenceValue> list = new List<PreferenceValue>();
			foreach (WindowsOptimizeCatalog.Setting item in WindowsOptimizeCatalog.Rows.Where((WindowsOptimizeCatalog.Setting s) => s.Portable))
			{
				try
				{
					Context? context3 = (item.Machine ? context2 : context);
					if (!(context3 == null))
					{
						View view = Inspect(context3, item);
						if (view.Block == null && WindowsOptimizeCatalog.TryPortableEncode(item, view.Read.Raw, out string encoded))
						{
							list.Add(new PreferenceValue(item.Id, encoded));
						}
					}
				}
				catch (Exception)
				{
				}
			}
			if (list.Count == 0)
			{
				return Error("没有可保存的项目，原配置未改动。");
			}
			using (_store.Acquire())
			{
				if (_host.Desktop() != context.Desktop)
				{
					return Stale();
				}
				_store.StorePreset(new PreferenceSet("MaxTool.WindowsPreferences/1", list.ToArray()));
				lock (_leases)
				{
					_leases.Remove("preset:current");
				}
				return new
				{
					ok = true,
					id = id2,
					count = list.Count,
					message = $"已保存 {list.Count} 项电脑配置（电源档位已自动转为通用格式，重装系统后导入自动匹配当前电源计划）。"
				};
			}
		});
	}

	public object ExportPreset(string id, string targetPath)
	{
		string id2 = id;
		string targetPath2 = targetPath;
		return Run(delegate
		{
			if (id2 != "current")
			{
				return Error("仅可导出「我的配置」。");
			}
			_host.Desktop();
			_store.Export(id2, targetPath2);
			return new
			{
				ok = true,
				message = "已导出我的配置（.mtcfg），重装系统后直接导入即可预览应用，不含账户或隐私信息。"
			};
		});
	}

	public object ImportPreset(string sourcePath)
	{
		string sourcePath2 = sourcePath;
		return Run(delegate
		{
			_host.Desktop();
			using (_store.Acquire())
			{
				_store.Import(sourcePath2);
				lock (_leases)
				{
					_leases.Remove("preset:current");
				}
				return new
				{
					ok = true,
					message = "已导入「我的配置」，请点击「预览与应用」核对后执行。"
				};
			}
		});
	}

	private static string? ResolvePortableTarget(WindowsOptimizeCatalog.Setting setting, PreferenceReading read, string encoded)
	{
		if (!WindowsOptimizeCatalog.AcceptsPortableValue(setting, encoded)) return null;
		if (setting.Kind == WindowsOptimizeCatalog.Argument.SchemeValue)
		{
			if (encoded.StartsWith("modern:", StringComparison.Ordinal))
			{
				int length = "modern:".Length;
				if (!uint.TryParse(encoded.Substring(length, encoded.Length - length), out var result))
				{
					return null;
				}
				return WindowsOptimizePower.Value(WindowsOptimizePower.ModernEnergySaverScope, result);
			}
			if (!WindowsOptimizePower.TryValue(read.Raw, out var scheme, out var _) || scheme == WindowsOptimizePower.ModernEnergySaverScope || !uint.TryParse(encoded, out var result2))
			{
				return null;
			}
			return WindowsOptimizePower.Value(scheme, result2);
		}
		return WindowsOptimizeUserAppearance.ResolvePortablePair(setting, read.Raw, encoded);
	}

	private Batch BatchFor(Context context, Context? machine, string id)
	{
		Title(id);
		bool flag = id == "system-default";
		PreferenceValue[] array;
		if (flag)
		{
			IEnumerable<PreferenceReceipt> enumerable = context.Book.Claims.Values.AsEnumerable();
			if (machine != null)
			{
				enumerable = enumerable.Concat(machine.Book.Claims.Values);
			}
			array = (from c in enumerable.OrderBy<PreferenceReceipt, string>((PreferenceReceipt c) => c.Id, StringComparer.Ordinal)
				select new PreferenceValue(c.Id, c.Prior)).ToArray();
		}
		else
		{
			CuratedSpec? curatedSpec = FindCurated(id);
			array = (((object?)curatedSpec == null) ? (_store.Preset(id) ?? throw new InvalidDataException()).Items : curatedSpec.Items);
		}
		int num = 0;
		List<string> list = new List<string>();
		List<Move> list2 = new List<Move>();
		PreferenceValue[] array2 = array;
		foreach (PreferenceValue preferenceValue in array2)
		{
			if (!WindowsOptimizeCatalog.ById.TryGetValue(preferenceValue.Id, out WindowsOptimizeCatalog.Setting? value))
			{
				list.Add(preferenceValue.Id + "：当前版本不支持此项");
				continue;
			}
			if (value.Machine && machine == null)
			{
				list.Add(value.Name + "：需要管理员权限，已跳过");
				continue;
			}
			try
			{
				View view = Inspect(value.Machine ? machine ?? throw new InvalidOperationException("Machine context unavailable.") : context, value);
				string? desired = (flag ? preferenceValue.Value : ResolvePortableTarget(value, view.Read, preferenceValue.Value));
				if (desired == null)
				{
					list.Add(value.Name + "：当前设备电源模式不匹配");
					continue;
				}
				if (!flag && view.Read.Raw == desired && view.Block == null)
				{
					num++;
					continue;
				}
				int index = (flag ? (-1) : Array.FindIndex(view.Read.Options, (WindowsOptimizeCatalog.Choice c) => c.Value == desired));
				Move? move = Plan(view, index, flag);
				if ((object?)move != null)
				{
					list2.Add(move);
				}
				else
				{
					list.Add(value.Name + "：" + (view.Block ?? view.Note ?? "当前环境不支持或目标不可用"));
				}
			}
			catch (Exception)
			{
				list.Add(value.Name + "：无法核对");
			}
		}
		return new Batch(Proof(new
		{
			id = id,
			Desktop = context.Desktop,
			requested = array,
			same = num,
			skipped = list,
			moves = list2
		}), array.Length, num, list.Count, list2.ToArray(), list.ToArray(), null);
	}

	public object PreviewPreset(string id)
	{
		string id2 = id;
		return Run(delegate
		{
			Context context = Inspect();
			Context? machine = SafeMachineContext();
			Batch batch = BatchFor(context, machine, id2);
			string token = Offer("preset:" + id2, context, batch.Moves, batch.Signature);
			return new
			{
				ok = true,
				id = id2,
				name = Title(id2),
				token = token,
				total = batch.Total,
				change = batch.Moves.Length,
				same = batch.Same,
				skip = batch.Skip,
				skipped = batch.Skipped,
				items = batch.Moves.Select((Move m) => new
				{
					id = m.Id,
					name = WindowsOptimizeCatalog.ById[m.Id].Name,
					from = m.From,
					to = m.To,
					same = false
				}).ToArray()
			};
		});
	}

	public object ApplyPreset(string id, string token, Action<int, int, string>? onProgress = null)
	{
		string id2 = id;
		string token2 = token;
		Action<int, int, string>? onProgress2 = onProgress;
		return Run(delegate
		{
			Lease? lease = Consume("preset:" + id2, token2);
			if ((object?)lease == null || lease.Changes.Length == 0)
			{
				return Stale();
			}
			using (_store.Acquire())
			{
				WindowsOptimizeCatalog.Setting? value;
				using ((lease.Changes.Any((Move m) => WindowsOptimizeCatalog.ById.TryGetValue(m.Id, out value) && value.Machine) && _machineStore != null) ? _machineStore.Acquire() : null)
				{
					Context context = Inspect();
					Context? machine = SafeMachineContext();
					Batch batch = BatchFor(context, machine, id2);
					if (!Live(lease) || lease.Desktop != context.Desktop || batch.Signature != lease.PresetProof || !batch.Moves.SequenceEqual(lease.Changes))
					{
						return Stale();
					}
					int num = 0;
					int num2 = 0;
					List<string> list = new List<string>();
					Move[] changes = lease.Changes;
					foreach (Move move in changes)
					{
						num2++;
						string name = WindowsOptimizeCatalog.ById[move.Id].Name;
						string? text;
						try
						{
							text = Commit(lease, move);
						}
						catch (Exception)
						{
							text = "无法核实结果，已停止后续操作。";
						}
						if (text != null)
						{
							list.Add(name + "：" + text);
							break;
						}
						num++;
						try
						{
							onProgress2?.Invoke(num, lease.Changes.Length, name);
						}
						catch (Exception)
						{
						}
					}
					int num3 = lease.Changes.Length - num2;
					string text2 = $"已读回确认 {num} 项，原已符合 {batch.Same} 项，预览跳过 {batch.Skip} 项。";
					if (list.Count > 0)
					{
						text2 += $" {list[0]} 其余 {num3} 项未执行。";
					}
					return new
					{
						ok = (list.Count == 0),
						applied = num,
						failed = list.Count,
						remaining = num3,
						skip = batch.Skip,
						skipped = batch.Skipped,
						errors = list,
						message = text2,
						rebootCount = 0
					};
				}
			}
		});
	}

	public WindowsOptimizeService(string settingsDataRoot, bool isolated)
		: this(new DesktopPreferences(), new WindowsOptimizeStore(AppContext.BaseDirectory, settingsDataRoot), () => Environment.TickCount64, isolated ? null : new WindowsOptimizeStore(AppContext.BaseDirectory, WindowsOptimizeMachineReceiptRoot.PathForWindows(), machine: true, WindowsOptimizeMachineReceiptRoot.Verify))
	{
		_isolated = isolated;
	}

	internal WindowsOptimizeService(IWindowsPreferenceHost host, WindowsOptimizeStore store, Func<long> clock, WindowsOptimizeStore? machineStore = null)
	{
		_host = host;
		_store = store;
		_machineStore = machineStore;
		_now = clock;
	}

	private static object Error(string message)
	{
		return new
		{
			ok = false,
			error = message,
			message = message
		};
	}

	private static object Stale()
	{
		return Error("设置、账户或确认内容已变化，请刷新后重新核对。");
	}

	private object Run(Func<object> action)
	{
		if (_isolated)
		{
			return Error("隔离验证模式不读取或更改 Windows 偏好。");
		}
		if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
		{
			return Error("有一项操作正在处理，请稍后刷新。");
		}
		try
		{
			return action();
		}
		catch (InvalidDataException)
		{
			return Error("记录格式、归属或内容不符，已停止。请核对配置和还原记录。");
		}
		catch (JsonException)
		{
			return Error("配置或还原记录无法识别，未用空白文件替换。");
		}
		catch (IOException)
		{
			return Error("记录被占用或读写失败，已停止。请刷新后核对当前值。");
		}
		catch (UnauthorizedAccessException)
		{
			return Error("无权访问设置或记录，已停止。请刷新后核对。");
		}
		catch (Exception)
		{
			return Error("无法核实桌面或设置状态，已停止。请刷新后核对。");
		}
		finally
		{
			Volatile.Write(ref _busy, 0);
		}
	}

	internal void DismissPreview(string token)
	{
		string token2 = token;
		if (string.IsNullOrEmpty(token2))
		{
			return;
		}
		lock (_leases)
		{
			string key = _leases.FirstOrDefault((KeyValuePair<string, Lease> pair) => pair.Value.Token == token2).Key;
			if (key != null)
			{
				_leases.Remove(key);
			}
		}
	}

	internal void InvalidatePreviews()
	{
		lock (_leases)
		{
			Interlocked.Increment(ref _generation);
			_leases.Clear();
		}
	}

	private Context Inspect(WindowsOptimizeStore? receipts = null)
	{
		int generation = Volatile.Read(ref _generation);
		PreferenceDesktop preferenceDesktop = _host.Desktop();
		return new Context(preferenceDesktop, (receipts ?? _store).Read(preferenceDesktop.Account), _store.Legacy(), generation);
	}

	private WindowsOptimizeStore Receipts(WindowsOptimizeCatalog.Setting setting)
	{
		if (!setting.Machine)
		{
			return _store;
		}
		return _machineStore ?? throw new InvalidOperationException("Machine receipts unavailable.");
	}

	private string Proof(object payload)
	{
		return Convert.ToHexString(HMACSHA256.HashData(_key, JsonSerializer.SerializeToUtf8Bytes(payload)));
	}

	private PreferenceReading Observe(WindowsOptimizeCatalog.Setting setting, PreferenceLegacy legacy)
	{
		PreferenceReading value = _host.Read(setting);
		string? text = value.Guard;
		if (!setting.Accepts(value.Raw, original: true) && text == null)
		{
			text = "保留现有的自定义系统值，仅供查看。";
		}
		if (setting.UsesPower)
		{
			Func<bool>? powerPlanInUse = PowerPlanInUse;
			if ((powerPlanInUse != null && powerPlanInUse()) || (setting.IsPlan && value.Options.All((WindowsOptimizeCatalog.Choice c) => c.Value != value.Raw)))
			{
				text = "电源计划正在由其他模式管理或已变化。";
			}
		}
		if (legacy.Held.Contains(setting.Id))
		{
			text = "与旧版还原记录可能冲突，本项仅供查看。";
		}
		return value with
		{
			Guard = text
		};
	}

	private View Inspect(Context context, WindowsOptimizeCatalog.Setting setting)
	{
		PreferenceReading read = Observe(setting, context.Legacy);
		PreferenceReceipt? claim = context.Book.Claims.GetValueOrDefault(setting.Id);
		string? text = ((read.Scope == null) ? null : (setting.Kind switch
		{
			WindowsOptimizeCatalog.Argument.SchemeValue => "本项只影响当前电源计划：", 
			WindowsOptimizeCatalog.Argument.Locale => "当前 Windows 地区：", 
			_ => "设置范围：", 
		} + read.Scope));
		string? text2 = text;
		bool apply = read.Guard == null && read.Options.Any((WindowsOptimizeCatalog.Choice c) => c.Value != read.Raw);
		bool undo = false;
		if (claim != null)
		{
			string text3 = setting.Display(claim.Prior, read.Options);
			bool flag = !setting.IsPlan || read.Options.Any((WindowsOptimizeCatalog.Choice c) => c.Value == claim.Prior);
			bool flag2 = claim.Prior == read.Raw;
			bool pairProof = WindowsOptimizeUserAppearance.HasPairTopologyProof(setting, claim);
			bool flag3 = pairProof && setting.SameScope(claim.Prior, read.Raw);
			undo = read.Guard == null && flag && flag3 && (flag2 || (claim.Verified && claim.Target == read.Raw));
			string text4 = ((!flag3) ? "旧记录属于已切换的电源计划/环境；直接改选将按当前环境更新记录。" : ((!flag) ? "原电源计划现已不可用；可直接改选当前可用项。" : (flag2 ? "当前已是原值，确认还原只会清除此项记录。" : ((!claim.Verified) ? ("上次操作未核实（原值：" + text3 + "）；可直接改选覆盖，或先在 Windows 中核对。") : ((read.Raw != claim.Target) ? ("此项已被其他操作更改（原值：" + text3 + "）；可直接改选。") : ("已改过（原值：" + text3 + "），可直接改选其他档位或点「还原」恢复。"))))));
			if (!pairProof) text4 = "旧记录无法确认经典图标键当时是否存在；已保留记录，不自动还原。请核对后再决定是否重新设置。";
			text2 = ((text2 == null) ? text4 : (text2 + "。 " + text4));
		}
		if (setting.IsPlan && read.Options.Length < 2 && text2 == null)
		{
			text2 = "此设备仅列出一个可用计划。";
		}
		string proof = Proof(new { context.Desktop, context.Generation, setting.Id, read, claim });
		return new View(setting, read, claim, proof, read.Guard, text2, apply, undo);
	}

	public object GetAllStates()
	{
		return Run(delegate
		{
			Dictionary<string, object> dictionary = new Dictionary<string, object>(StringComparer.Ordinal);
			Context? context = null;
			try
			{
				context = Inspect();
			}
			catch (Exception)
			{
			}
			Context? context2 = null;
			if (_machineStore != null)
			{
				try
				{
					context2 = Inspect(_machineStore);
				}
				catch (Exception)
				{
				}
			}
			WindowsOptimizeCatalog.Setting[] rows = WindowsOptimizeCatalog.Rows;
			foreach (WindowsOptimizeCatalog.Setting setting in rows)
			{
				try
				{
					if (setting.Machine && context2 == null)
					{
						PreferenceReading read = _host.Read(setting);
						dictionary[setting.Id] = new
						{
							current = Array.FindIndex(read.Options, (WindowsOptimizeCatalog.Choice c) => c.Value == read.Raw),
							label = setting.Display(read.Raw, read.Options),
							unsupported = (read.Guard ?? "整机备份或其账户归属无法核对；仅供查看。"),
							notice = read.Scope,
							canApply = false,
							canRevert = false,
							canExportBackup = false,
							options = read.Options.Select((WindowsOptimizeCatalog.Choice c) => new
							{
								label = c.Label
							}).ToArray(),
							observation = ""
						};
					}
					else
					{
						Context? context3 = (setting.Machine ? context2 : context);
						if (context3 == null)
						{
							throw new InvalidOperationException();
						}
						View view = Inspect(context3, setting);
						PreferenceReading reading = view.Read;
						dictionary[setting.Id] = new
						{
							current = Array.FindIndex(reading.Options, (WindowsOptimizeCatalog.Choice c) => c.Value == reading.Raw),
							label = setting.Display(reading.Raw, reading.Options),
							unsupported = view.Block,
							notice = view.Note,
							options = reading.Options.Select((WindowsOptimizeCatalog.Choice c) => new
							{
								label = c.Label
							}).ToArray(),
							canApply = view.Apply,
							canRevert = view.Undo,
							canExportBackup = (setting.Machine && view.Claim != null),
							observation = view.Proof,
							partner = PairPartners.GetValueOrDefault(setting.Id)
						};
					}
				}
				catch (Exception)
				{
					dictionary[setting.Id] = new
					{
						current = -1,
						label = "无法核对",
						unsupported = "当前无法读取此项。",
						canApply = false,
						canRevert = false,
						options = Array.Empty<object>(),
						observation = ""
					};
				}
			}
			foreach (string key in WindowsOptimizeCatalog.Links.Keys)
			{
				bool flag = _host.PageAvailable(key);
				dictionary[key] = new
				{
					current = -1,
					label = (flag ? "Windows 设置入口" : "当前 Windows 版本不提供"),
					unsupported = (flag ? null : "当前 Windows 版本不提供此入口。"),
					canApply = false,
					canRevert = false,
					options = Array.Empty<object>(),
					observation = ""
				};
			}
			string? legacyNotice = ((context == null) ? "账户、会话或还原记录无法核实，已暂停更改。请检查原始记录后刷新。" : context.Legacy.Notice);
			return new
			{
				ok = true,
				total = dictionary.Count,
				states = dictionary,
				legacyNotice = legacyNotice
			};
		});
	}

	public object OpenSettings(string id)
	{
		string id2 = id;
		return Run(delegate
		{
			if (!WindowsOptimizeCatalog.Links.ContainsKey(id2) || !_host.PageAvailable(id2))
			{
				return Error("此设置入口在当前 Windows 版本不可用。");
			}
			_host.OpenPage(id2);
			return new
			{
				ok = true,
				message = "已请求打开 Windows 设置，具体选择请在系统中完成。"
			};
		});
	}

	private static Move? Plan(View view, int index, bool restore)
	{
		bool flag;
		if (!restore)
		{
			if (view.Apply)
			{
				flag = (uint)index >= (uint)view.Read.Options.Length;
				goto IL_0037;
			}
		}
		else if (view.Undo && view.Claim != null)
		{
			flag = index != -1;
			goto IL_0037;
		}
		goto IL_012a;
		IL_0037:
		if (!flag && (!restore || view.Claim != null))
		{
			string text = (restore ? (view.Claim ?? throw new InvalidOperationException("Missing restore receipt.")).Prior : view.Read.Options[index].Value);
			string raw = view.Read.Raw;
			if ((!restore && text == raw) || !view.Setting.Accepts(text, restore) || !view.Setting.SameScope(raw, text))
			{
				return null;
			}
			string text2 = ((view.Read.Scope == null) ? "" : (" · " + view.Read.Scope));
			return new Move(view.Setting.Id, index, restore, raw, text, view.Proof, view.Setting.Display(raw, view.Read.Options) + text2, (restore && text == raw) ? "确认原值并清除本项还原记录" : (view.Setting.Display(text, view.Read.Options) + text2));
		}
		goto IL_012a;
		IL_012a:
		return null;
	}

	private string Offer(string key, Context context, Move[] moves, string? presetProof = null)
	{
		string text = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
		lock (_leases)
		{
			if (context.Generation != _generation)
			{
				throw new InvalidOperationException();
			}
			_leases[key] = new Lease(text, _now() + 90000, context.Generation, context.Desktop, moves, presetProof);
			return text;
		}
	}

	private Lease? Consume(string key, string token)
	{
		lock (_leases)
		{
			if (!_leases.TryGetValue(key, out Lease? value) || value.Token != token)
			{
				return null;
			}
			_leases.Remove(key);
			return Live(value) ? value : null;
		}
	}

	private bool Live(Lease lease)
	{
		if (lease.Generation == Volatile.Read(ref _generation))
		{
			return _now() < lease.Deadline;
		}
		return false;
	}

	public object PreviewItem(string id, int index, bool restore, string observation, bool pair = false, string peerObservation = "")
	{
		string id2 = id;
		string observation2 = observation;
		if (!pair)
		{
			return Run(delegate
			{
				if (!WindowsOptimizeCatalog.ById.TryGetValue(id2, out WindowsOptimizeCatalog.Setting? value))
				{
					return Error("未识别的系统偏好。");
				}
				if (value.Machine)
				{
					string? guard = _host.Read(value).Guard;
					if (guard != null)
					{
						return Error(guard);
					}
				}
				Context context = Inspect(Receipts(value));
				View view = Inspect(context, value);
				if (view.Proof != observation2)
				{
					return Stale();
				}
				Move? move = Plan(view, index, restore);
				if (move == null)
				{
					return Error(view.Block ?? view.Note ?? "目标无效或当前值已符合要求。");
				}
				string id3 = id2;
				int index2 = index;
				bool restore2 = restore;
				string name = value.Name;
				string from = move.From;
				string to = move.To;
				bool flag = move.Target != "1";
				if (flag)
				{
					string text = id2;
					flag = ((text == "accessibility.feedback-activation-sound" || text == "accessibility.feedback-warning") ? true : false);
				}
				return new
				{
					ok = true,
					id = id3,
					index = index2,
					restore = restore2,
					name = name,
					from = from,
					to = to,
					warning = (flag ? "关闭或还原此偏好后，相关辅助功能提示可能不再出现。若你依赖该提示，请取消。此操作不会改变辅助功能或快捷键的开启状态。" : null),
					token = Offer(id2, context, new Move[1] { move })
				};
			});
		}
		if (!restore)
		{
			return PreviewPowerPair(id2, index, observation2, peerObservation);
		}
		return Error("双槽操作只用于设置；请分别还原，或预览「还原我的更改」。");
	}

	public object ApplyState(string id, int index, string token, bool pair = false)
	{
		if (!pair)
		{
			return CommitItem(id, index, restore: false, token);
		}
		return ApplyPowerPair(id, index, token);
	}

	public object RevertItem(string id, string token)
	{
		return CommitItem(id, -1, restore: true, token);
	}

	private object CommitItem(string id, int index, bool restore, string token)
	{
		string id2 = id;
		string token2 = token;
		return Run(delegate
		{
			if (WindowsOptimizeCatalog.ById.TryGetValue(id2, out WindowsOptimizeCatalog.Setting? value))
			{
				Lease? lease = Consume(id2, token2);
				if ((object?)lease != null && lease.Changes[0].Index == index && lease.Changes[0].Restore == restore)
				{
					if (value.Machine)
					{
						if (_host.Desktop() != lease.Desktop || !Live(lease))
						{
							return Stale();
						}
						string? guard = _host.Read(value).Guard;
						if (guard != null)
						{
							return Error(guard);
						}
						Context context = Inspect(Receipts(value));
						if (Plan(Inspect(context, value), index, restore) != lease.Changes[0])
						{
							return Stale();
						}
					}
					using (Receipts(value).Acquire())
					{
						string? text = Commit(lease, lease.Changes[0]);
						if (text != null)
						{
							return Error(text);
						}
						string id3 = id2;
						string message;
						if (value.Machine)
						{
							message = value.Kind switch
							{
								WindowsOptimizeCatalog.Argument.ScheduledTask => restore ? "已读回并还原计划任务启用状态。" : "已保存并读回计划任务启用状态，不会运行或删除任务。", 
								WindowsOptimizeCatalog.Argument.GameTuning => restore ? "已读回并还原游戏兼容配置原值。" : "已保存并读回游戏兼容配置值，不重启系统，不核验游戏实际效果。", 
								_ => (restore ? "已读回并还原整机存储原值。" : "已保存并读回整机配置值，未核验当前调度效果。") + ((id2 == "machine.mmcss.games-gpu-legacy") ? "微软文档说明 Windows 不使用此旧值调度 GPU；仅保存旧配置值，不会提升 GPU 优先级或帧率。" : ""), 
							};
						}
						else
						{
							string text2 = (restore ? "已核对原值并完成还原。" : (value.Kind switch
							{
								WindowsOptimizeCatalog.Argument.SchemeValue => "已写入并读回电源计划。实际采用由设备和 Windows 决定。", 
								WindowsOptimizeCatalog.Argument.UserAppearance => "已写入并读回个人偏好。外观可能要在重新登录后更新。", 
								WindowsOptimizeCatalog.Argument.GameTuning => "已写入并读回游戏兼容配置值，不重启系统，不核验游戏实际效果。", 
								_ => "已应用并读回确认。", 
							}));
							message = text2;
						}
						return new
						{
							ok = true,
							id = id3,
							message = message
						};
					}
				}
			}
			return Stale();
		});
	}

	public object ExportMachineReceipt(string id)
	{
		string id2 = id;
		return Run(delegate
		{
			if (!WindowsOptimizeCatalog.ById.TryGetValue(id2, out WindowsOptimizeCatalog.Setting? value) || !value.Machine)
			{
				return Error("未识别的整机备份。");
			}
			if (!Inspect(Receipts(value)).Book.Claims.TryGetValue(id2, out PreferenceReceipt? value2))
			{
				return Error("没有属于当前账户的备份。");
			}
			if (value.Kind == WindowsOptimizeCatalog.Argument.ScheduledTask)
			{
				WindowsOptimizeScheduledTasks.Rule rule = WindowsOptimizeScheduledTasks.Definition(value);
				return new
				{
					ok = true,
					snapshot = new
					{
						schema = "MaxTool.MachinePreferenceBackup/1",
						id = id2,
						scope = "machine",
						tasks = rule.Tasks,
						originalPattern = value2.Prior,
						written = value2.Target,
						verified = value2.Verified
					}
				};
			}
			if (value.Kind == WindowsOptimizeCatalog.Argument.GameTuning)
			{
				WindowsOptimizeGameTuning.Rule rule2 = WindowsOptimizeGameTuning.Definition(value);
				string id3 = id2;
				string hive = rule2.Hive;
				string hive2 = ((hive == "HKLM") ? "HKEY_LOCAL_MACHINE" : ((!(hive == "HKU")) ? "HKEY_CURRENT_USER" : "HKEY_CURRENT_USER + HKEY_USERS\\.DEFAULT"));
				return new
				{
					ok = true,
					snapshot = new
					{
						schema = "MaxTool.MachinePreferenceBackup/1",
						id = id3,
						scope = "machine",
						hive = hive2,
						path = rule2.Path,
						fields = rule2.Fields,
						shape = rule2.Shape.ToString(),
						originalRaw = value2.Prior,
						originalExists = !WindowsOptimizeGameTuning.IsAbsent(rule2, value2.Prior),
						written = value2.Target,
						verified = value2.Verified
					}
				};
			}
			WindowsOptimizeMachineProfile.Rule rule3 = WindowsOptimizeMachineProfile.Definition(value);
			return new
			{
				ok = true,
				snapshot = new
				{
					schema = "MaxTool.MachinePreferenceBackup/1",
					id = id2,
					scope = "machine",
					registry = "HKEY_LOCAL_MACHINE\\" + rule3.Path,
					field = rule3.Field,
					kind = ((rule3.Kind == RegistryValueKind.DWord) ? "REG_DWORD" : "REG_SZ"),
					originalExists = (value2.Prior != "unset"),
					original = ((value2.Prior == "unset") ? null : value2.Prior),
					written = value2.Target,
					verified = value2.Verified
				}
			};
		});
	}

	private string? Commit(Lease lease, Move move)
	{
		if (!WindowsOptimizeCatalog.ById[move.Id].UsesPower)
		{
			return CommitCore(lease, move);
		}
		object powerPlanGate = PowerPlanGate;
		if (!Monitor.TryEnter(powerPlanGate))
		{
			return "稳态节能正在处理电源计划，未切换。";
		}
		try
		{
			return CommitCore(lease, move);
		}
		finally
		{
			Monitor.Exit(powerPlanGate);
		}
	}

	private string? CommitCore(Lease lease, Move move, bool stagePower = false)
	{
		WindowsOptimizeCatalog.Setting setting = WindowsOptimizeCatalog.ById[move.Id];
		WindowsOptimizeStore windowsOptimizeStore = Receipts(setting);
		Context context = Inspect(windowsOptimizeStore);
		PreferenceBook book = context.Book;
		View view = Inspect(context, setting);
		if (!Live(lease) || context.Desktop != lease.Desktop || Plan(view, move.Index, move.Restore) != move)
		{
			return "设置或确认内容已变化，本项未执行，请刷新后重新核对。";
		}
		if (move.Restore && move.Prior == move.Target)
		{
			book.Claims.Remove(move.Id);
			windowsOptimizeStore.Save(book);
			return null;
		}
		// A saved prior is ours only while the current value still equals our verified target.
		// If the user selects that prior, stage a legal current -> target receipt until readback.
		var previous = view.Claim;
		bool flag = !move.Restore && previous != null && previous.Verified && previous.Target == move.Prior
			&& WindowsOptimizeUserAppearance.HasPairTopologyProof(setting, previous)
			&& setting.Accepts(previous.Prior, original: true) && setting.SameScope(previous.Prior, move.Target);
		string text = flag ? previous!.Prior : move.Prior;
		string transactionPrior = flag && text == move.Target ? move.Prior : text;
		if (move.Restore && previous == null) throw new InvalidOperationException("Missing restore receipt.");
		PreferenceReceipt preferenceReceipt = (move.Restore && previous != null ? previous with
		{
			Verified = false,
			Stamp = Guid.NewGuid()
		} : new PreferenceReceipt(move.Id, transactionPrior, move.Target, Guid.NewGuid(), Verified: false,
			PairTopologyBound: WindowsOptimizeUserAppearance.IsPairSetting(setting) ? true : null));
		book.Claims[move.Id] = preferenceReceipt;
		windowsOptimizeStore.Save(book);
		try
		{
			PreferenceReading preferenceReading = Observe(setting, _store.Legacy());
			if (!Live(lease) || _host.Desktop() != lease.Desktop || preferenceReading.Guard != null || preferenceReading.Raw != move.Prior || !preferenceReading.Options.SequenceEqual(view.Read.Options) || windowsOptimizeStore.Read(book.Account).Digest != book.Digest || !Live(lease))
			{
				if (view.Claim != null)
				{
					book.Claims[move.Id] = view.Claim;
				}
				else
				{
					book.Claims.Remove(move.Id);
				}
				windowsOptimizeStore.Save(book);
				return "设置或确认内容已变化，本项未执行，请刷新后重新核对。";
			}
			bool flag2;
			if (!stagePower)
			{
				flag2 = _host.Request(setting, move.Prior, move.Target, lease.Desktop);
			}
			else
			{
				if (setting.Kind != WindowsOptimizeCatalog.Argument.SchemeValue)
				{
					goto IL_0371;
				}
				flag2 = _host.StagePower(setting, move.Prior, move.Target, lease.Desktop);
			}
			if (flag2)
			{
				PreferenceReading preferenceReading2 = Observe(setting, _store.Legacy());
				if (preferenceReading2.Guard != null || preferenceReading2.Raw != move.Target || _host.Desktop() != lease.Desktop || lease.Generation != Volatile.Read(ref _generation))
				{
					return "写入后未能核实结果，已保留记录，不会自动重试。";
				}
				if (move.Restore || (flag && move.Target == text))
				{
					book.Claims.Remove(move.Id);
				}
				else
				{
					book.Claims[move.Id] = preferenceReceipt with
					{
						Verified = true
					};
				}
				windowsOptimizeStore.Save(book);
				return null;
			}
			goto IL_0371;
			IL_0371:
			return "写入后未能核实结果，已保留记录，不会自动重试。";
		}
		catch (Exception)
		{
			return "写入后未能核实结果，已保留记录，不会自动重试。";
		}
	}
}
