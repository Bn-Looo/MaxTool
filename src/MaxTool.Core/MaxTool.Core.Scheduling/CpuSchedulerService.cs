using System;
using MaxTool.Core.Models;

namespace MaxTool.Core.Scheduling;

public sealed class CpuSchedulerService
{
	public const long GlobalFallbackCcd0Revision = -101L;

	public const long GlobalFallbackCcd1Revision = -102L;

	private CpuLiveAffinitySession? _manualAffinity;

	private readonly object _sync = new object();

	private readonly CpuScheduleStore _store;

	private CpuScheduleSession? _active;

	private CpuApplyState? _blocked;

	private long _retryAfter;

	public CpuScheduleStore Store => _store;

	public CpuTopology Topology => CpuTopology.Current;

	public string GlobalCorePreference { get; set; } = "auto";

	public bool AutoImport
	{
		get
		{
			return _store.AutoImport;
		}
		set
		{
			_store.AutoImport = value;
		}
	}

	public CpuAffinitySnapshot InspectAffinity(GameEntry? game, string gameId)
	{
		lock (_sync)
		{
			return InspectAffinityLocked(game, gameId);
		}
	}

	private CpuAffinitySnapshot InspectAffinityLocked(GameEntry? game, string gameId)
	{
		string gameId2 = gameId;
		if (game != null && game.IsCurrentlyRunning)
		{
			int? runningPid = game.RunningPid;
			if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4 && Same(game.Id, gameId2))
			{
				string image = game.MainExecutablePath ?? "";
				int pid = runningPid.Value;
				if (!Eligible(game) || !CatalogMatches(gameId2, image, pid) || _store.IsExcluded(gameId2))
				{
					return Snapshot("untrusted_game");
				}
				if (!_store.IsReadable)
				{
					return Snapshot("stale_revision");
				}
				try
				{
					CpuLiveAffinitySession? manualAffinity = _manualAffinity;
					if (manualAffinity != null && !manualAffinity.SameInstance(gameId2, pid, image))
					{
						return Snapshot("stale_affinity");
					}
					if (_manualAffinity == null)
					{
						_manualAffinity = new CpuLiveAffinitySession(_store, gameId2, pid, image, () => CatalogMatches(gameId2, image, pid));
					}
					CpuScheduleSession? active = _active;
					if (active != null && active.SameInstance(gameId2, pid, image))
					{
						(long, int[])? existingReservation = active.ExistingReservation;
						if (existingReservation.HasValue)
						{
							(long, int[]) valueOrDefault = existingReservation.GetValueOrDefault();
							_manualAffinity.SeedExistingReservation(valueOrDefault.Item1, valueOrDefault.Item2);
						}
					}
					return _manualAffinity.Snapshot();
				}
				catch (Exception e) when (CpuScheduleSession.Expected(e))
				{
					return Snapshot("observe_failed");
				}
			}
		}
		return Snapshot("not_running");
		CpuAffinitySnapshot Snapshot(string reason)
		{
			return new CpuAffinitySnapshot
			{
				GameId = gameId2,
				MembershipRevision = _store.MembershipRevision,
				ConfigRevision = (Get(gameId2)?.ConfigRevision ?? 0),
				ReasonCode = reason,
				Message = AffinityMessage(reason)
			};
		}
	}

	public CpuAffinityResponse ChangeAffinity(GameEntry? game, string gameId, CpuAffinityRequest request)
	{
		string gameId2 = gameId;
		lock (_sync)
		{
			CpuLiveAffinitySession? manualAffinity = _manualAffinity;
			if (game != null && game.IsCurrentlyRunning)
			{
				int? runningPid = game.RunningPid;
				if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4 && Same(gameId2, game.Id))
				{
					if (!Eligible(game) || !CatalogMatches(gameId2, game.MainExecutablePath, runningPid.Value) || _store.IsExcluded(gameId2))
					{
						return Reject("untrusted_game");
					}
					if (manualAffinity == null || !manualAffinity.SameInstance(gameId2, runningPid.Value, game.MainExecutablePath ?? ""))
					{
						return Reject("stale_affinity");
					}
					if (request == null || !manualAffinity.TakeTicket(request.AffinityRevision, out CpuLiveAffinitySession.Ticket? ticket))
					{
						return Reject("stale_affinity");
					}
					try
					{
						CpuScheduleChangeResult cpuScheduleChangeResult = manualAffinity.Change(request, ticket);
						CpuAffinitySnapshot cpuAffinitySnapshot = InspectAffinityLocked(game, gameId2);
						if (cpuScheduleChangeResult.Ok && cpuAffinitySnapshot.ReasonCode != "ok")
						{
							return Reject("observe_failed", cpuAffinitySnapshot);
						}
						return new CpuAffinityResponse(cpuScheduleChangeResult.Ok, cpuScheduleChangeResult.Changed, cpuScheduleChangeResult.ReasonCode, AffinityMessage(cpuScheduleChangeResult.ReasonCode), cpuAffinitySnapshot);
					}
					catch (Exception e) when (CpuScheduleSession.Expected(e))
					{
						return Reject("observe_failed", InspectAffinityLocked(game, gameId2));
					}
				}
			}
			return Reject("not_running");
		}
		CpuAffinityResponse Reject(string code, CpuAffinitySnapshot? actual = null)
		{
			return new CpuAffinityResponse(Ok: false, Changed: false, code, AffinityMessage(code), actual ?? new CpuAffinitySnapshot
			{
				GameId = gameId2,
				ReasonCode = code,
				Message = AffinityMessage(code)
			});
		}
	}

	private bool ReleaseManualAffinity()
	{
		CpuLiveAffinitySession? manualAffinity = _manualAffinity;
		_manualAffinity = null;
		if (manualAffinity == null)
		{
			return true;
		}
		try
		{
			return manualAffinity.Release();
		}
		catch (Exception e) when (CpuScheduleSession.Expected(e))
		{
			return false;
		}
		finally
		{
			manualAffinity.Dispose();
		}
	}

	private static string AffinityMessage(string code)
	{
		return code switch
		{
			"ok" => "已操作并读回核对。", 
			"unchanged" => "当前值已符合请求，没有改动。", 
			"not_running" => "请先启动这款游戏，才能读取或调整本局实际亲和性。", 
			"untrusted_game" => "无法确认是同一游戏的安全实例，未操作。", 
			"stale_affinity" => "进程、线程或当前值已变化，请重新读取再调整。", 
			"stale_revision" => "游戏调度配置或名单已变化，请重新打开后重试。", 
			"unavailable_cpu" => "所选处理器已不可用，或没有剩余可用处理器。", 
			"unsupported" => "此项无法通过当前 Windows 接口安全写入并还原。", 
			"conflicting_affinity" => "进程与线程硬范围、整核避让或软偏好有冲突，请先恢复冲突的单项。", 
			"persist_failed" => "每游戏方案没有保存，本次可确认的运行中改动已还原。", 
			"observe_failed" => "无法读回核对实际状态，请重新读取。", 
			"rolled_back" => "请求未成功，已核对较早值或回滚。", 
			"restore_unconfirmed" => "还原未获确认；没有强制覆盖其他程序的改动。", 
			"original_missing" => "没有这项的本局手动原值可还原。", 
			"invalid_rule" => "调度参数无效或不兼容，未写入。", 
			_ => "系统未接受调度请求。", 
		};
	}

	public CpuSchedulerService(string? appDataRoot = null)
	{
		_store = new CpuScheduleStore(appDataRoot);
	}

	public CpuScheduleSettings? Get(string gameId)
	{
		return _store.Get(gameId);
	}

	public CpuScheduleChangeResult Save(string gameId, CpuScheduleSettings cfg)
	{
		lock (_sync)
		{
			return Save(gameId, cfg, _store.MembershipRevision, cfg?.ConfigRevision ?? 0, Topology.Revision);
		}
	}

	public CpuScheduleChangeResult Save(string gameId, CpuScheduleSettings cfg, long expectedMembershipRevision, long expectedConfigRevision, string expectedTopologyRevision, bool confirmTopologyChange = false)
	{
		lock (_sync)
		{
			if (string.IsNullOrWhiteSpace(gameId))
			{
				return CpuScheduleChangeResult.Failure("invalid_id");
			}
			if (_store.IsExcluded(gameId))
			{
				return CpuScheduleChangeResult.Failure("excluded");
			}
			if (cfg == null || !cfg.IsValid())
			{
				return CpuScheduleChangeResult.Failure("invalid_rule");
			}
			CpuScheduleSettings? cpuScheduleSettings = Get(gameId);
			if (_store.MembershipRevision != expectedMembershipRevision || (cpuScheduleSettings?.ConfigRevision ?? 0) != expectedConfigRevision)
			{
				return CpuScheduleChangeResult.Failure("stale_revision");
			}
			CpuTopology cpuTopology = CpuTopology.Refresh();
			if (!string.Equals(expectedTopologyRevision, cpuTopology.Revision, StringComparison.Ordinal))
			{
				return CpuScheduleChangeResult.Failure("topology_changed");
			}
			CpuScheduleSettings cpuScheduleSettings2 = cfg.Clone();
			cpuScheduleSettings2.Normalize(cpuTopology.NumberLimit);
			cpuScheduleSettings2.TopologyShape = cpuScheduleSettings?.TopologyShape;
			if (cpuScheduleSettings2.HasAffinityPlan)
			{
				if (!confirmTopologyChange && cpuScheduleSettings != null && cpuScheduleSettings.TopologyShape == null && cpuScheduleSettings.HasAffinityPlan)
				{
					return CpuScheduleChangeResult.Failure("topology_changed");
				}
				if (confirmTopologyChange)
				{
					cpuScheduleSettings2.TopologyShape = null;
				}
				CpuAffinityPlan plan;
				string? text = cpuTopology.Plan(cpuScheduleSettings2, cpuTopology.SystemMask, out plan);
				if (text != null)
				{
					return CpuScheduleChangeResult.Failure(text);
				}
				cpuScheduleSettings2.TopologyShape = cpuTopology.Shape;
			}
			CpuScheduleChangeResult cpuScheduleChangeResult = _store.Save(gameId, cpuScheduleSettings2, cpuTopology.NumberLimit, expectedMembershipRevision, expectedConfigRevision);
			if (!cpuScheduleChangeResult.Ok)
			{
				return cpuScheduleChangeResult;
			}
			if (Same(_blocked?.GameId, gameId))
			{
				_blocked = null;
			}
			return cpuScheduleChangeResult;
		}
	}

	public CpuScheduleChangeResult ChangeGameMembership(string gameId, bool excluded, long expectedMembershipRevision, Func<string, bool> confirmedStopped, long? expectedConfigRevision = null)
	{
		if (string.IsNullOrWhiteSpace(gameId))
		{
			return CpuScheduleChangeResult.Failure("invalid_id");
		}
		ArgumentNullException.ThrowIfNull(confirmedStopped, "confirmedStopped");
		lock (_sync)
		{
			if (_store.MembershipRevision != expectedMembershipRevision)
			{
				return CpuScheduleChangeResult.Failure("stale_revision");
			}
			if (Same(_active?.GameId, gameId) || Same(_manualAffinity?.GameId, gameId))
			{
				return CpuScheduleChangeResult.Failure("in_use");
			}
			long num = Get(gameId)?.ConfigRevision ?? 0;
			bool flag;
			try
			{
				flag = confirmedStopped(gameId);
			}
			catch
			{
				flag = false;
			}
			if (!flag)
			{
				return CpuScheduleChangeResult.Failure("not_idle");
			}
			if (Same(_active?.GameId, gameId) || Same(_manualAffinity?.GameId, gameId) || (Get(gameId)?.ConfigRevision ?? 0) != num)
			{
				return CpuScheduleChangeResult.Failure("stale_revision");
			}
			return _store.SetGameExcluded(gameId, excluded, expectedMembershipRevision, expectedConfigRevision);
		}
	}

	private static bool Same(string? a, string? b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static bool Eligible(GameEntry? game)
	{
		if (game != null && game.Platform != GamePlatform.RunningProcess && !game.Id.StartsWith("running:", StringComparison.OrdinalIgnoreCase))
		{
			AntiCheatInfo antiCheat = game.AntiCheat;
			if (antiCheat != null && !antiCheat.HasAntiCheat && antiCheat.RiskLevel == AntiCheatRiskLevel.None)
			{
				return CpuNative.SamePath(game.MainExecutablePath, game.MainExecutablePath);
			}
		}
		return false;
	}

	private static bool CatalogMatches(string id, string? image, int pid)
	{
		GameEntry? gameEntry = CpuScheduleRuntime.FindGame(id);
		if (gameEntry != null && Eligible(gameEntry) && Same(gameEntry.Id, id) && CpuNative.SamePath(gameEntry.MainExecutablePath, image))
		{
			if (gameEntry.RunningPid.HasValue)
			{
				return gameEntry.RunningPid == pid;
			}
			return true;
		}
		return false;
	}

	public CpuApplyState? ReapplyExplicitlySaved(GameEntry game)
	{
		lock (_sync)
		{
			return SyncInternal(game);
		}
	}

	public CpuApplyState? Sync(GameEntry? game)
	{
		lock (_sync)
		{
			return SyncInternal(game);
		}
	}

	private static CpuApplyState WithMessage(CpuApplyState s, string message)
	{
		return new CpuApplyState
		{
			GameId = s.GameId,
			Pid = s.Pid,
			ConfigRevision = s.ConfigRevision,
			Applied = s.Applied,
			Message = message,
			AppliedCpus = s.AppliedCpus,
			PriorityClass = s.PriorityClass,
			CorePolicy = s.CorePolicy,
			RenderThreadIds = s.RenderThreadIds,
			LogicThreadIds = s.LogicThreadIds,
			PinnedCoreIndices = s.PinnedCoreIndices,
			LogicCoreIndices = s.LogicCoreIndices,
			RenderThreadShare = s.RenderThreadShare,
			AvoidedThreads = s.AvoidedThreads,
			IsolationApplied = s.IsolationApplied,
			AtUtc = s.AtUtc
		};
	}

	private bool TryBuildGlobalCcdFallback(out CpuScheduleSettings fallbackRule, out long fallbackRevision, out string ccdLabel)
	{
		fallbackRule = new CpuScheduleSettings();
		fallbackRevision = 0L;
		ccdLabel = string.Empty;
		string pref = HybridCoreSchedulerService.NormalizeMode(GlobalCorePreference);
		if (pref != "prefer_p" && pref != "prefer_e")
		{
			return false;
		}
		CpuTopology topology = Topology;
		if (CoreParkingService.AnalyzeEfficiencyClasses(topology).IsHybrid || topology.Clusters.Count < 2)
		{
			return false;
		}
		int clusterIndex = ((pref == "prefer_p") ? 0 : 1);
		List<int> cpus = new List<int>();
		foreach (int cpu in topology.Clusters[clusterIndex].LogicalCpus)
		{
			if (topology.AvailableCpus.Contains(cpu))
			{
				cpus.Add(cpu);
			}
		}
		if (cpus.Count == 0)
		{
			return false;
		}
		fallbackRevision = ((clusterIndex == 0) ? GlobalFallbackCcd0Revision : GlobalFallbackCcd1Revision);
		ccdLabel = ((clusterIndex == 0) ? "CCD0" : "CCD1");
		fallbackRule = new CpuScheduleSettings
		{
			CoreRangeOn = true,
			CorePolicy = "soft",
			CoreCpus = cpus,
			SoftCpuSetMode = "select",
			SoftCpus = new List<int>(cpus),
			PriorityClass = "leave",
			TopologyShape = topology.Shape,
			ConfigRevision = fallbackRevision
		};
		return true;
	}

	private CpuApplyState? SyncInternal(GameEntry? game)
	{
		string id;
		int pid;
		long revision;
		if (game != null && game.IsCurrentlyRunning)
		{
			int? runningPid = game.RunningPid;
			if (runningPid.HasValue && runningPid.GetValueOrDefault() > 4 && !string.IsNullOrWhiteSpace(game.Id) && game.RunningPid != Environment.ProcessId && game.Platform != GamePlatform.RunningProcess && !_store.IsExcluded(game.Id))
			{
				id = game.Id;
				pid = runningPid.Value;
				string image = game.MainExecutablePath ?? "";
				if (_manualAffinity != null && !_manualAffinity.SameInstance(id, pid, image))
				{
					ReleaseInternal();
				}
				if (_active != null && (!Same(_active.GameId, id) || _active.Pid != pid))
				{
					ReleaseInternal(releaseManual: false);
				}
				CpuScheduleSettings? cpuScheduleSettings = _store.Get(id);
				revision = cpuScheduleSettings?.ConfigRevision ?? 0;
				bool hasExplicitRule = cpuScheduleSettings != null && (cpuScheduleSettings.HasAffinityPlan || (cpuScheduleSettings.PriorityClass != "leave" && !(cpuScheduleSettings.PriorityClass == "normal" && cpuScheduleSettings.ConfigRevision == 0L)));
				bool isFallback = false;
				string fallbackLabel = string.Empty;
				CpuScheduleSettings? effectiveSettings = cpuScheduleSettings;
				long effectiveRevision = revision;
				if (!hasExplicitRule && TryBuildGlobalCcdFallback(out CpuScheduleSettings fallbackRule, out long fallbackRevision, out string ccdLabel))
				{
					effectiveSettings = fallbackRule;
					effectiveRevision = fallbackRevision;
					isFallback = true;
					fallbackLabel = ccdLabel;
				}
				CpuLiveAffinitySession? manualAffinity = _manualAffinity;
				if (manualAffinity == null || !manualAffinity.ManualMode)
				{
					CpuApplyState? blocked = _blocked;
					if (blocked != null && Same(blocked.GameId, id) && blocked.Pid == pid && blocked.ConfigRevision == effectiveRevision && Environment.TickCount64 < _retryAfter)
					{
						return blocked;
					}
				}
				_blocked = null;
				try
				{
					if (!_store.IsReadable)
					{
						return Refuse("配置不可读，原文件未改动。");
					}
					if (!Eligible(game) || !CatalogMatches(id, image, pid))
					{
						return Refuse("未能核对游戏归属或检测到保护状态，未接管进程。", retry: true);
					}
					CpuLiveAffinitySession? manualAffinity2 = _manualAffinity;
					if (manualAffinity2 != null && manualAffinity2.ManualMode)
					{
						return manualAffinity2.ObserveStatus(effectiveRevision);
					}
					if (_active != null)
					{
						if (!_active.SameInstance(id, pid, image))
						{
							return Refuse("原游戏实例已结束或已更换，请重新确认。");
						}
						if (_active.ConfigRevision == effectiveRevision && effectiveSettings != null)
						{
							CpuApplyState polled = _active.Poll();
							if (isFallback && polled.Applied)
							{
								return WithMessage(polled, $"首页核心调度兜底：已优先 {fallbackLabel}（软核心集，未覆盖单游戏规则）");
							}
							return polled;
						}
						if (!ReleaseInternal())
						{
							return Refuse("旧方案无法完整还原，本次未套用新方案。");
						}
					}
					if (!isFallback)
					{
						if (cpuScheduleSettings == null)
						{
							if (!_store.AutoImport)
							{
								return null;
							}
							cpuScheduleSettings = _store.EnsureForAutoImport(id, Topology.NumberLimit);
							if (cpuScheduleSettings == null)
							{
								return Refuse("自动入库未写入，未应用方案。", retry: true);
							}
							revision = cpuScheduleSettings.ConfigRevision;
							effectiveSettings = cpuScheduleSettings;
							effectiveRevision = revision;
						}
						if (cpuScheduleSettings.HasAffinityPlan && cpuScheduleSettings.TopologyShape == null)
						{
							return Refuse("旧方案没有处理器拓扑记录，请核对核心或线程选项后重新保存。");
						}
						if (!cpuScheduleSettings.HasAffinityPlan && (cpuScheduleSettings.PriorityClass == "leave" || (cpuScheduleSettings.PriorityClass == "normal" && cpuScheduleSettings.ConfigRevision == 0L)))
						{
							return new CpuApplyState
							{
								GameId = id,
								Pid = pid,
								ConfigRevision = revision,
								PriorityClass = cpuScheduleSettings.PriorityClass,
								Message = "已保存，保持游戏原有调度。"
							};
						}
						if (!_store.Matches(id, revision))
						{
							return Refuse("磁盘上的方案已变化，未操作进程。");
						}
					}
					else
					{
						CpuScheduleSettings? latest = _store.Get(id);
						if (latest != null && (latest.HasAffinityPlan || (latest.PriorityClass != "leave" && !(latest.PriorityClass == "normal" && latest.ConfigRevision == 0L))))
						{
							return Refuse("检测到单游戏专属调度规则已更新，已让路。");
						}
					}
					_active = new CpuScheduleSession(_store, id, pid, image, effectiveSettings!, () => CatalogMatches(id, image, pid));
					_active.Start();
					CpuApplyState state = _active.Poll();
					if (isFallback && state.Applied)
					{
						return WithMessage(state, $"首页核心调度兜底：已优先 {fallbackLabel}（软核心集，未覆盖单游戏规则）");
					}
					return state;
				}
				catch (Exception ex) when (CpuScheduleSession.Expected(ex))
				{
					string text2 = ((ex is InvalidOperationException) ? ex.Message : "进程访问或读回未确认。");
					return Refuse(text2, _active == null);
				}
			}
		}
		ReleaseInternal();
		_blocked = null;
		return null;
		CpuApplyState Refuse(string text, bool retry = false)
		{
			bool flag = ReleaseInternal();
			_retryAfter = ((retry && flag) ? (Environment.TickCount64 + 30000) : long.MaxValue);
			return _blocked = new CpuApplyState
			{
				GameId = id,
				Pid = pid,
				ConfigRevision = revision,
				Message = text + (flag ? "" : " 有设置无法确认已还原，未覆盖外部改动。")
			};
		}
	}

	public CpuApplyState? ReadActual(string gameId, int pid)
	{
		lock (_sync)
		{
			CpuLiveAffinitySession? manualAffinity = _manualAffinity;
			if (manualAffinity != null && manualAffinity.ManualMode && Same(manualAffinity.GameId, gameId) && manualAffinity.Pid == pid)
			{
				return manualAffinity.ObserveStatus(_store.Get(gameId)?.ConfigRevision ?? 0);
			}
			CpuScheduleSession? active = _active;
			if (active == null || !Same(active.GameId, gameId) || active.Pid != pid || (active.ConfigRevision >= 0 && _store.Get(gameId)?.ConfigRevision != active.ConfigRevision))
			{
				return null;
			}
			try
			{
				return active.Read();
			}
			catch (Exception e) when (CpuScheduleSession.Expected(e))
			{
				return new CpuApplyState
				{
					GameId = gameId,
					Pid = pid,
					ConfigRevision = active.ConfigRevision,
					Message = "本局读回未确认。"
				};
			}
		}
	}

	public void Release()
	{
		lock (_sync)
		{
			ReleaseInternal();
		}
	}

	private bool ReleaseInternal(bool releaseManual = true)
	{
		bool flag = !releaseManual || ReleaseManualAffinity();
		CpuScheduleSession? active = _active;
		_active = null;
		if (active == null)
		{
			return flag;
		}
		try
		{
			return active.Restore() && flag;
		}
		catch (Exception e) when (CpuScheduleSession.Expected(e))
		{
			return false;
		}
		finally
		{
			active.Dispose();
		}
	}
}
