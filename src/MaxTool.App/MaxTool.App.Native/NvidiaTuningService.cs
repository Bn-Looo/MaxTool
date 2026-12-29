using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using MaxTool.App.Services;

namespace MaxTool.App.Native;

public sealed class NvidiaTuningService
{
	private static readonly TimeSpan ProbeCache = TimeSpan.FromSeconds(5.0);

	private static readonly object Sync = new object();

	private NvidiaTuningProbe? _cached;

	private long _cachedAt;

	private long _adapterGeneration;

	private string _authoredAdapter = string.Empty;

	private int[] _authoredCurve = Array.Empty<int>();

	private const int MaxAnchorDeltaKhz = 1500000;

	internal long AttachmentGeneration => Interlocked.Read(ref _adapterGeneration);

	private static string StateFilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MaxTool", "egpu-tune-state.json");

	internal void InvalidateAttachment()
	{
		Interlocked.Increment(ref _adapterGeneration);
	}

	private void EnsureSameTarget(NvidiaExternalAttachment.Snapshot expected, long generation)
	{
		if (generation != AttachmentGeneration)
		{
			throw new InvalidOperationException("外接显卡状态已变动，已暂停写入");
		}
		NvidiaExternalAttachment.Snapshot snapshot = NvidiaExternalAttachment.Read();
		if (snapshot.Target != "ready" || snapshot.Identity != expected.Identity || snapshot.AttachmentToken != expected.AttachmentToken || snapshot.Handle != expected.Handle || generation != AttachmentGeneration || NvidiaExternalAttachment.IsCompetingTunerRunning())
		{
			throw new InvalidOperationException("外接显卡身份未重新确认，或其它调校程序正在运行；已暂停写入");
		}
	}

	public NvidiaTuningProbe Probe(bool force = false)
	{
		lock (Sync)
		{
			long tickCount = Environment.TickCount64;
			long attachmentGeneration = AttachmentGeneration;
			if (!force && _cached != null && _cached.AdapterGeneration == attachmentGeneration && (double)(tickCount - _cachedAt) < ProbeCache.TotalMilliseconds)
			{
				return _cached;
			}
			NvidiaTuningProbe nvidiaTuningProbe = new NvidiaTuningProbe
			{
				SampledAt = tickCount,
				AdapterGeneration = attachmentGeneration
			};
			try
			{
				nvidiaTuningProbe.Attachment = NvidiaExternalAttachment.Read();
				nvidiaTuningProbe.NvApiAvailable = nvidiaTuningProbe.Attachment.DriverReady && NvidiaNvApi.Available;
				if (nvidiaTuningProbe.Attachment.Target != "ready")
				{
					nvidiaTuningProbe.StatusText = "外接显卡尚未准备好";
					nvidiaTuningProbe.ErrorText = ((nvidiaTuningProbe.Attachment.Target == "ambiguous") ? "检测到多个候选或拓扑不明确；不选择第一张显卡" : "未取得唯一、已启动并可关联的外接显卡");
					return Cache(nvidiaTuningProbe, tickCount);
				}
				nint handle = nvidiaTuningProbe.Attachment.Handle;
				nvidiaTuningProbe.VerifiedAdapterIdentity = nvidiaTuningProbe.Attachment.Identity;
				nvidiaTuningProbe.GpuName = nvidiaTuningProbe.Attachment.Name;
				nvidiaTuningProbe.Architecture = NvidiaNvApi.GetArchitecture(handle);
				int[] array = Array.Empty<int>();
				try
				{
					(int CoreCount, int[] TunableMemSlots) tuple = NvidiaNvApi.ReadVfSlotLayout(handle);
					int item = tuple.CoreCount;
					array = tuple.TunableMemSlots;
					nvidiaTuningProbe.AnchorCount = ((item > 0) ? item : NvidiaNvApi.CountVfSlots(ReadMaskForCount(handle)));
				}
				catch (Exception ex)
				{
					nvidiaTuningProbe.ErrorText = "读取 V/F 槽位失败：" + ex.Message;
				}
				try
				{
					nvidiaTuningProbe.Curve = NvidiaNvApi.ReadCurve(handle);
					nvidiaTuningProbe.CurveReadable = nvidiaTuningProbe.Curve.Count > 0;
					if (nvidiaTuningProbe.Curve.Count > 0 && (nvidiaTuningProbe.AnchorCount <= 0 || nvidiaTuningProbe.AnchorCount > nvidiaTuningProbe.Curve.Count))
					{
						nvidiaTuningProbe.AnchorCount = nvidiaTuningProbe.Curve.Count;
					}
				}
				catch (Exception ex2)
				{
					nvidiaTuningProbe.ErrorText = "读取曲线失败：" + ex2.Message;
				}
				try
				{
					if (nvidiaTuningProbe.AnchorCount > 0)
					{
						nvidiaTuningProbe.DeltasKhz = NvidiaNvApi.ReadCurveDeltas(handle, nvidiaTuningProbe.AnchorCount);
						nvidiaTuningProbe.FullCurveDeltaRead = nvidiaTuningProbe.AnchorCount > 1 && nvidiaTuningProbe.DeltasKhz.Length == nvidiaTuningProbe.AnchorCount && nvidiaTuningProbe.Curve.Count == nvidiaTuningProbe.AnchorCount;
						nvidiaTuningProbe.LastAuthoredCurveMatches = nvidiaTuningProbe.FullCurveDeltaRead && _authoredAdapter == nvidiaTuningProbe.VerifiedAdapterIdentity && CurveMatches(_authoredCurve, nvidiaTuningProbe.DeltasKhz);
					}
					NvidiaNvApi.P0OffsetObservation p0 = NvidiaNvApi.ReadP0OffsetObservation(handle);
                    nvidiaTuningProbe.P0OffsetsVerified = p0.AutoRestoreVerified;
                    nvidiaTuningProbe.P0MemoryDeltaKhz = p0.MemoryDeltaKhz;
                    (int, int, int) tuple2 = p0.LegacyOffsets();
                    if (!p0.AutoRestoreVerified) nvidiaTuningProbe.ErrorText = (nvidiaTuningProbe.ErrorText + " P0 偏移读回不完整，暂缓自动恢复。").Trim();
					nvidiaTuningProbe.HasMemorySlots = array.Length != 0;
					(nvidiaTuningProbe.GraphicsDeltaKhz, nvidiaTuningProbe.MemoryDeltaKhz, _) = tuple2;
					if (array.Length != 0)
					{
						int[] values = NvidiaNvApi.ReadMemoryVfDeltas(handle, array);
						if (values.Length == array.Length && values.All((int value) => value == values[0]))
						{
							nvidiaTuningProbe.VerifiedMemoryOffsetKhz = values[0];
						}
						if (values.Length != 0)
						{
							nvidiaTuningProbe.MemoryDeltaKhz = values[^1];
						}
					}
                    else if (p0.TableValid && p0.MemoryDeltaKhz.HasValue)
                    {
                        nvidiaTuningProbe.MemoryDeltaKhz = p0.MemoryDeltaKhz.Value;
                        nvidiaTuningProbe.VerifiedMemoryOffsetKhz = p0.MemoryDeltaKhz.Value;
                    }
					nvidiaTuningProbe.CoreVoltDeltaUv = tuple2.Item3;
					if (nvidiaTuningProbe.P0OffsetsVerified && nvidiaTuningProbe.FullCurveDeltaRead && nvidiaTuningProbe.DeltasKhz.Skip(1).All((int x) => x == 0) && nvidiaTuningProbe.VerifiedMemoryOffsetKhz == 0 && tuple2.Item1 == 0 && tuple2.Item2 == 0 && tuple2.Item3 == 0)
					{
						string s = string.Join(";", nvidiaTuningProbe.Curve.Select(((int Mv, int Mhz) p) => FormattableString.Invariant($"{p.Mv}:{p.Mhz}")));
						nvidiaTuningProbe.StockFingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
					}
				}
				catch (Exception ex3)
				{
					nvidiaTuningProbe.ErrorText = (nvidiaTuningProbe.ErrorText + " 读取偏移失败：" + ex3.Message).Trim();
				}
				nvidiaTuningProbe.StatusText = (nvidiaTuningProbe.CurveReadable ? $"可读：{nvidiaTuningProbe.AnchorCount} 个锚点" : "接口存在但曲线读取失败");
			}
			catch (Exception ex4)
			{
				nvidiaTuningProbe.StatusText = "探测异常";
				nvidiaTuningProbe.ErrorText = ex4.Message;
			}
			return Cache(nvidiaTuningProbe, tickCount);
		}
	}

	public NvidiaTuningResult Apply(IReadOnlyList<(int Mv, int Mhz)>? curve, int coreOffsetMhz, int memOffsetMhz, int voltCapMv, string? expectedAdapterIdentity = null, long? expectedAdapterGeneration = null, Func<NvidiaTuningProbe, bool>? autoGuard = null, Func<bool>? autoContinueGuard = null, Func<bool>? autoDrsWriteGuard = null)
	{
		NvidiaTuningResult nvidiaTuningResult = new NvidiaTuningResult
		{
			CustomCurve = (curve != null && curve.Count > 1)
		};
		lock (Sync)
		{
			NvidiaTuningProbe probe = Probe(force: true);
			if (!probe.CurveReadable || probe.Attachment.Target != "ready" || probe.VerifiedAdapterIdentity.Length == 0 || (expectedAdapterIdentity != null && probe.VerifiedAdapterIdentity != expectedAdapterIdentity) || (expectedAdapterGeneration.HasValue && probe.AdapterGeneration != expectedAdapterGeneration))
			{
				nvidiaTuningResult.Message = ((probe.ErrorText.Length > 0) ? probe.ErrorText : "曲线不可读，拒绝写入");
				return nvidiaTuningResult;
			}
			nvidiaTuningResult.AnchorVoltages = probe.Curve.Select(pt=>pt.Mv).ToArray();
            if (curve != null && (!probe.FullCurveDeltaRead || !curve.Select(pt=>pt.Mv).SequenceEqual(nvidiaTuningResult.AnchorVoltages)))
            {
                nvidiaTuningResult.Message = "显卡曲线点位已改变，未应用，请重新读取";
                return nvidiaTuningResult;
            }
            if (NvidiaExternalAttachment.IsCompetingTunerRunning())
            {
                nvidiaTuningResult.Message = "检测到其它显卡调校程序在运行，本次未写入";
				return nvidiaTuningResult;
			}
			nint handle = probe.Attachment.Handle;
			bool flag = false;
            bool automatic = autoGuard != null || autoContinueGuard != null || autoDrsWriteGuard != null;
            bool autoInterrupted = false;
            bool anyMutationAttempted = false;
            bool rollbackStarted = false;
            string drsNote = string.Empty;
            bool CheckContinuation()
            {
                if (autoInterrupted) return false;
                try { return autoContinueGuard?.Invoke() == true; }
                catch { return false; }
            }
            void BeforeAutomaticMutation()
            {
                try
                {
                    EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
                    if (!CheckContinuation()) throw new InvalidOperationException("自动调校暂缓：独显负载或连接状态已变动");
                    EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
                }
                catch
                {
                    // A failed guard ends the transaction, including automatic
                    // rollback. Do not retry a newly uncertain physical card.
                    autoInterrupted = true;
                    throw;
                }
                anyMutationAttempted = true;
                flag = true;
            }
            Action? beforeMutation = automatic ? BeforeAutomaticMutation : null;
            bool DrsMayWrite()
            {
                if (autoInterrupted || autoDrsWriteGuard == null || !CheckContinuation()) return false;
                try
                {
                    EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
                    if (!autoDrsWriteGuard()) return false;
                    EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
                    return true;
                }
                catch { return false; }
            }

			(int CoreCount, int[] TunableMemSlots) tuple = NvidiaNvApi.ReadVfSlotLayout(handle);
			int item = tuple.CoreCount;
			int[] item2 = tuple.TunableMemSlots;
			int num = ((item > 0) ? item : probe.Curve.Count);
			int[] array = ((num > 0) ? NvidiaNvApi.ReadCurveDeltas(handle, num) : ((probe.DeltasKhz.Length != 0) ? ((int[])probe.DeltasKhz.Clone()) : Array.Empty<int>()));
            NvidiaNvApi.P0OffsetObservation initialP0 = NvidiaNvApi.ReadP0OffsetObservation(handle);
            if (automatic && (!probe.P0OffsetsVerified || !initialP0.AutoRestoreVerified))
            {
                nvidiaTuningResult.Message = "P0 偏移未完整读回，本次未自动写入";
                return nvidiaTuningResult;
            }
			(int, int, int) offsets = initialP0.LegacyOffsets();
			int[] array2 = NvidiaNvApi.ReadMemoryVfDeltas(handle, item2);
			if (!automatic)
			{
				goto IL_026c;
			}
			if (array.SequenceEqual(probe.DeltasKhz) && offsets.Item1 == 0 && offsets.Item3 == 0)
			{
				bool flag2;
				if (item2.Length == 0)
				{
					flag2 = offsets.Item2 != probe.VerifiedMemoryOffsetKhz;
				}
				else
				{
					if (offsets.Item2 != 0 || array2.Length != item2.Length)
					{
						goto IL_092c;
					}
					flag2 = array2.Any((int v) => v != probe.VerifiedMemoryOffsetKhz);
				}
				if (!flag2 && autoGuard != null && autoGuard(probe) && CheckContinuation())
				{
					goto IL_026c;
				}
			}
			goto IL_092c;
			IL_026c:
			try
			{
				List<(int, int)> list = new List<(int, int)>(probe.Curve.Count);
				for (int i = 0; i < probe.Curve.Count; i++)
				{
					double num2 = ((i < array.Length) ? ((double)array[i] / 1000.0) : 0.0);
					list.Add((probe.Curve[i].Mv, (int)Math.Round((double)probe.Curve[i].Mhz - num2)));
				}
				IReadOnlyList<(int, int)>? readOnlyList = curve;
				if ((readOnlyList == null || readOnlyList.Count <= 1) && coreOffsetMhz != 0 && list.Count > 1)
				{
					readOnlyList = list.Select<(int, int), (int, int)>(((int Mv, int Mhz) point) => (point.Mv, point.Mhz + coreOffsetMhz)).ToList();
				}
				if (voltCapMv > 0)
				{
					IReadOnlyList<(int, int)> readOnlyList2 = ((readOnlyList != null && readOnlyList.Count > 1) ? readOnlyList : list);
					IReadOnlyList<(int, int)> readOnlyList3 = readOnlyList2;
					if (readOnlyList3.Count > 1)
					{
						readOnlyList = ApplyVoltCap(readOnlyList3, voltCapMv);
					}
				}
				int[]? array3 = null;
				if (readOnlyList != null && readOnlyList.Count > 1 && array.Length > 1)
				{
					int[] array5 = (nvidiaTuningResult.AppliedDeltasKhz = ComputeDeltas(list, readOnlyList, array.Length));
					array3 = array5;
				}
				else if (array.Length > 1 && array.Any((int d) => d != 0))
				{
					int[] array5 = (nvidiaTuningResult.AppliedDeltasKhz = new int[array.Length]);
					array3 = array5;
				}
				int wantedMemKhz = memOffsetMhz * 1000;
				bool num3 = item2.Length != 0;
				if (num3)
				{
					if (offsets.Item1 != 0 || offsets.Item2 != 0 || offsets.Item3 != 0)
					{
						EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
						if (!automatic) flag = true;
						NvidiaNvApi.WriteP0Offsets(handle, 0, 0, 0, beforeMutation);
					}
					EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
					if (!automatic) flag = true;
					NvidiaNvApi.WriteClockBoostTable(handle, array3 ?? array, item2, wantedMemKhz, beforeWrite: beforeMutation);
				}
				else
				{
					EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
					if (!automatic) flag = true;
					NvidiaNvApi.WriteP0Offsets(handle, 0, wantedMemKhz, 0, beforeMutation);
					if (array3 != null && array3.Length > 1)
					{
						EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
						if (!automatic) flag = true;
						NvidiaNvApi.WriteClockBoostTable(handle, array3, null, null, beforeWrite: beforeMutation);
					}
				}
				nvidiaTuningResult.GraphicsDeltaKhz = coreOffsetMhz;
				nvidiaTuningResult.MemoryDeltaKhz = memOffsetMhz;
				Thread.Sleep(120);
				int khz;
				bool flag3;
				if (num3)
				{
					int[] array7 = NvidiaNvApi.ReadMemoryVfDeltas(handle, item2);
					khz = ((array7.Length != 0) ? array7[^1] : 0);
					flag3 = array7.Length == item2.Length && array7.All((int d) => d == wantedMemKhz);
				}
				else
				{
					flag3 = NvidiaNvApi.TryReadMemoryP0OffsetKhz(handle, out khz) && khz == wantedMemKhz;
				}
				if (coreOffsetMhz != 0 && nvidiaTuningResult.AppliedDeltasKhz.Length == 0)
				{
					flag3 = false;
				}
				bool flag4 = true;
				string text = string.Empty;
				if (nvidiaTuningResult.AppliedDeltasKhz.Length != 0)
				{
					int[] array8 = NvidiaNvApi.ReadCurveDeltas(handle, nvidiaTuningResult.AppliedDeltasKhz.Length);
					flag4 = array8.Length == nvidiaTuningResult.AppliedDeltasKhz.Length;
					if (!flag4)
					{
						text = $"（长度 写{nvidiaTuningResult.AppliedDeltasKhz.Length} 读{array8.Length}）";
					}
					else
					{
						for (int j = 1; j < array8.Length; j++)
						{
							if (Math.Abs(array8[j] - nvidiaTuningResult.AppliedDeltasKhz[j]) > 15000)
							{
								flag4 = false;
								text = $"（锚点{j}: 写{nvidiaTuningResult.AppliedDeltasKhz[j]} 读{array8[j]}）";
								break;
							}
						}
					}
				}
				EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
				nvidiaTuningResult.Verified = flag3 && flag4;
				nvidiaTuningResult.Ok = nvidiaTuningResult.Verified;
				if (nvidiaTuningResult.Verified)
				{
					nvidiaTuningResult.VerifiedAdapterIdentity = probe.VerifiedAdapterIdentity;
					if (!string.IsNullOrEmpty(probe.StockFingerprint))
					{
						nvidiaTuningResult.OriginalStockFingerprint = probe.StockFingerprint;
					}
					else if (list.Count > 1)
					{
						string stockRaw = string.Join(";", list.Select(((int Mv, int Mhz) pt) => FormattableString.Invariant($"{pt.Mv}:{pt.Mhz}")));
						nvidiaTuningResult.OriginalStockFingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stockRaw)));
					}
					_authoredAdapter = probe.VerifiedAdapterIdentity;
					_authoredCurve = nvidiaTuningResult.AppliedDeltasKhz.ToArray();
					if (!NvidiaNvApi.TrySetCudaForceP2State(forceP2: false, out string note, automatic ? DrsMayWrite : null))
                        drsNote = "；" + note;
				}
				nvidiaTuningResult.Message = (nvidiaTuningResult.Verified ? "已写入并回读确认" : ((!flag3) ? $"显存偏移回读不一致（写入 {wantedMemKhz}，读回 {khz}）" : ("曲线增量回读不一致" + text)));
				if (nvidiaTuningResult.Verified && drsNote.Length > 0) nvidiaTuningResult.Message += drsNote;
                if (!nvidiaTuningResult.Verified)
				{
					string message = nvidiaTuningResult.Message;
					EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
					flag = false;
                    rollbackStarted = true;
					try
					{
						Restore(handle, array, offsets, item2, array2, beforeMutation);
					}
					catch (Exception ex)
					{
						throw new InvalidOperationException(message + "；回滚未确认：" + ex.Message, ex);
					}
					nvidiaTuningResult.RolledBack = true;
					nvidiaTuningResult.Ok = false;
					nvidiaTuningResult.Message = message + "，已自动回滚";
				}
				SaveState(probe, nvidiaTuningResult, voltCapMv);
				_cached = null;
				_cachedAt = 0L;
			}
			catch (Exception ex2)
			{
				_cached = null;
				nvidiaTuningResult.Ok = false;
				nvidiaTuningResult.Verified = false;
                if (automatic && (autoInterrupted || rollbackStarted))
                {
                    nvidiaTuningResult.Message = anyMutationAttempted ? ex2.Message + "；可能已部分写入，未自动补写或回滚，须重新确认同卡状态" : ex2.Message + "；本次未写入";
                    return nvidiaTuningResult;
                }
				if (!flag)
				{
					nvidiaTuningResult.Message = ex2.Message;
					return nvidiaTuningResult;
				}
				try
				{
					EnsureSameTarget(probe.Attachment, probe.AdapterGeneration);
                    rollbackStarted = true;
					Restore(handle, array, offsets, item2, array2, beforeMutation);
					nvidiaTuningResult.RolledBack = true;
				}
				catch (Exception ex3)
				{
					nvidiaTuningResult.Message = ex2.Message + "；回滚也失败：" + ex3.Message;
					return nvidiaTuningResult;
				}
				nvidiaTuningResult.Ok = false;
				nvidiaTuningResult.Message = ex2.Message + "；已回滚";
			}
			return nvidiaTuningResult;
			IL_092c:
			nvidiaTuningResult.Message = "写入前状态已变化，未自动覆盖";
			return nvidiaTuningResult;
		}
	}

	public NvidiaTuningResult Revert(string? expectedAdapterIdentity = null, long? expectedAdapterGeneration = null)
	{
		NvidiaTuningResult nvidiaTuningResult = new NvidiaTuningResult();
		lock (Sync)
		{
			NvidiaTuningProbe nvidiaTuningProbe = Probe(force: true);
			if (nvidiaTuningProbe.Attachment.Target != "ready" || NvidiaExternalAttachment.IsCompetingTunerRunning() || (expectedAdapterIdentity != null && nvidiaTuningProbe.VerifiedAdapterIdentity != expectedAdapterIdentity) || (expectedAdapterGeneration.HasValue && nvidiaTuningProbe.AdapterGeneration != expectedAdapterGeneration))
			{
				nvidiaTuningResult.Message = "外接显卡身份未确认，或其它调校程序正在运行；本次未还原";
				return nvidiaTuningResult;
			}
			nint handle = nvidiaTuningProbe.Attachment.Handle;
			try
			{
				EnsureSameTarget(nvidiaTuningProbe.Attachment, nvidiaTuningProbe.AdapterGeneration);
				(int CoreCount, int[] TunableMemSlots) tuple = NvidiaNvApi.ReadVfSlotLayout(handle);
				int item = tuple.CoreCount;
				int[] item2 = tuple.TunableMemSlots;
				int num = Math.Max((item > 0) ? item : Probe().AnchorCount, 2);
				NvidiaNvApi.WriteP0Offsets(handle, 0, 0, 0);
				EnsureSameTarget(nvidiaTuningProbe.Attachment, nvidiaTuningProbe.AdapterGeneration);
				NvidiaNvApi.WriteClockBoostTable(handle, new int[num], (item2.Length != 0) ? item2 : null, (item2.Length != 0) ? new int?(0) : null);
				var observedP0 = NvidiaNvApi.ReadP0OffsetObservation(handle);
				int num2 = NvidiaNvApi.ReadEffectiveMemoryOffsetKhz(handle);
				EnsureSameTarget(nvidiaTuningProbe.Attachment, nvidiaTuningProbe.AdapterGeneration);
				int[] array = NvidiaNvApi.ReadCurveDeltas(handle, num);
				bool flag;
				if (item2.Length != 0)
				{
					int[] array2 = NvidiaNvApi.ReadMemoryVfDeltas(handle, item2);
					flag = array2.Length == item2.Length && array2.All((int x) => x == 0);
				}
				else
				{
					flag = NvidiaNvApi.TryReadMemoryP0OffsetKhz(handle, out var khz) && khz == 0;
				}
				nvidiaTuningResult.Ok = observedP0.ConfirmedStockOffsets && num2 == 0 && flag && array.Length == num && array.Skip(1).All((int x) => x == 0);
				if (nvidiaTuningResult.Ok)
				{
					nvidiaTuningResult.VerifiedAdapterIdentity = nvidiaTuningProbe.VerifiedAdapterIdentity;
					_authoredAdapter = string.Empty;
					_authoredCurve = Array.Empty<int>();
				}
				nvidiaTuningResult.Verified = nvidiaTuningResult.Ok;
				nvidiaTuningResult.Message = (nvidiaTuningResult.Ok ? "已恢复到出厂曲线" : "恢复后回读仍有偏移");
				if (nvidiaTuningResult.Ok)
				{
					if (!NvidiaNvApi.TrySetCudaForceP2State(forceP2: true, out string note))
                        nvidiaTuningResult.Message += "；" + note;
					ClearState();
				}
				_cached = null;
				_cachedAt = 0L;
			}
			catch (Exception ex)
			{
				nvidiaTuningResult.Ok = false;
				nvidiaTuningResult.Message = "恢复失败：" + ex.Message;
			}
			return nvidiaTuningResult;
		}
	}

	internal static string RestoreState(NvidiaTuningProbe p, string stockHash, int[]? history, int cap, int core, int memory)
		=> RestoreState(p, stockHash, history, cap, core, memory, null);

	internal static string RestoreState(NvidiaTuningProbe p, string stockHash, int[]? history, int cap, int core, int memory, IReadOnlyList<(int Mv, int Mhz)>? customCurve, int[]? anchorVoltages = null)
	{
		NvidiaTuningProbe p2 = p;
		int[]? history2 = history;
        if (!p2.P0OffsetsVerified) return "waiting-confirmation";
        if (p2.HasMemorySlots && p2.P0MemoryDeltaKhz != 0) return "foreign-curve";
		if (p2.FullCurveDeltaRead && p2.CurveReadable && p2.Curve.Count >= 5 && p2.DeltasKhz.Length == p2.Curve.Count)
		{
			int? verifiedMemoryOffsetKhz = p2.VerifiedMemoryOffsetKhz;
			if (verifiedMemoryOffsetKhz.HasValue)
			{
				int valueOrDefault = verifiedMemoryOffsetKhz.GetValueOrDefault();
				if (string.IsNullOrEmpty(stockHash) || p2.GraphicsDeltaKhz != 0 || p2.CoreVoltDeltaUv != 0 || (p2.HasMemorySlots && p2.MemoryDeltaKhz != valueOrDefault) || (valueOrDefault != 0 && valueOrDefault != (long)memory * 1000L))
				{
					return "foreign-curve";
				}
				List<(int, int)> list = p2.Curve.Select(((int Mv, int Mhz) point, int i) => (Mv: point.Mv, Mhz: (int)Math.Round((double)point.Mhz - (double)p2.DeltasKhz[i] / 1000.0))).ToList();
				string s = string.Join(";", list.Select<(int, int), string>(((int Mv, int Mhz) pt) => FormattableString.Invariant($"{pt.Mv}:{pt.Mhz}")));
				string text = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
				List<(int, int)> curve = (customCurve != null && customCurve.Count > 1)
					? customCurve.ToList()
					: list.Select<(int, int), (int, int)>(((int Mv, int Mhz) pt) => (pt.Mv, pt.Mhz + core)).ToList();
				int[] target = ComputeDeltas(list, ApplyVoltCap(curve, cap), list.Count);
				bool flag = p2.DeltasKhz.Skip(1).All((int x) => x == 0);
				bool flag2 = history2 != null && history2.Length > 1 && CurveMatches(history2, p2.DeltasKhz);
				bool num = CurveMatches(target, p2.DeltasKhz);
				var layout = anchorVoltages is {Length: >1} ? anchorVoltages : customCurve?.Select(pt=>pt.Mv).ToArray();
                bool sameGrid = layout is {Length: >1} && layout.SequenceEqual(p2.Curve.Select(pt=>pt.Mv));
                if (layout is {Length: >1} && !sameGrid) return "foreign-curve";
                bool flag3 = history2 != null && history2.Length == p2.DeltasKhz.Length && history2.Length > 1 && sameGrid;
				if ((num || flag2) && valueOrDefault == (long)memory * 1000L)
				{
					if (cap > 0 && (!EgpuCurveAnalysis.CappedVoltFromCurve(p2.Curve, out var capVoltMv) || Math.Abs((long)cap - (long)capVoltMv) > 15))
					{
						return "voltage-unverified";
					}
					return "already-matches";
				}
				if (flag && valueOrDefault == 0 && (p2.StockFingerprint == stockHash || flag3))
				{
					return "factory";
				}
				if (text != stockHash && !flag3)
				{
					return "foreign-curve";
				}
				if (flag && valueOrDefault == (long)memory * 1000L && valueOrDefault != 0)
				{
					return "partial";
				}
				if (flag2 && valueOrDefault == 0 && memory != 0)
				{
					return "partial";
				}
				if (flag3 && history2 != null && Enumerable.Range(1, p2.DeltasKhz.Length - 1).All((int i) => p2.DeltasKhz[i] == 0 || Math.Abs((long)p2.DeltasKhz[i] - (long)history2[i]) <= 15000))
				{
					return "partial";
				}
				return "foreign-curve";
			}
		}
		return "waiting-confirmation";
	}

	internal static bool CurveMatches(int[] target, int[] observed)
	{
		int[] target2 = target;
		int[] observed2 = observed;
		if (target2.Length > 1 && observed2.Length == target2.Length)
		{
			return Enumerable.Range(1, target2.Length - 1).All((int i) => Math.Abs((long)target2[i] - (long)observed2[i]) <= 15000);
		}
		return false;
	}

	private static void Restore(nint gpu, int[] deltas, (int GraphicsDeltaKhz, int MemoryDeltaKhz, int CoreVoltDeltaUv) offsets, int[] memSlots, int[] memBeforeKhz, Action? beforeWrite = null)
	{
		if (memSlots.Length != 0)
		{
			NvidiaNvApi.WriteP0Offsets(gpu, offsets.GraphicsDeltaKhz, offsets.MemoryDeltaKhz, offsets.CoreVoltDeltaUv, beforeWrite);
			NvidiaNvApi.WriteClockBoostTable(gpu, (deltas.Length > 1) ? deltas : null, memSlots, null, memBeforeKhz, beforeWrite);
		}
		else
		{
			NvidiaNvApi.WriteP0Offsets(gpu, offsets.GraphicsDeltaKhz, offsets.MemoryDeltaKhz, offsets.CoreVoltDeltaUv, beforeWrite);
			if (deltas.Length > 1)
			{
				NvidiaNvApi.WriteClockBoostTable(gpu, deltas, null, null, beforeWrite: beforeWrite);
			}
		}
        NvidiaNvApi.P0OffsetObservation restoredP0 = NvidiaNvApi.ReadP0OffsetObservation(gpu);
        if (beforeWrite != null && !restoredP0.AllKnown)
            throw new InvalidOperationException("自动回滚后 P0 偏移读回不完整");
		(int, int, int) tuple = restoredP0.LegacyOffsets();
		(int, int, int) tuple2 = offsets;
		if (tuple.Item1 != tuple2.Item1 || tuple.Item2 != tuple2.Item2 || tuple.Item3 != tuple2.Item3 || !NvidiaNvApi.ReadMemoryVfDeltas(gpu, memSlots).SequenceEqual(memBeforeKhz) || (deltas.Length > 1 && !NvidiaNvApi.ReadCurveDeltas(gpu, deltas.Length).Skip(1).SequenceEqual(deltas.Skip(1))))
		{
			throw new InvalidOperationException("还原后逐项读回与原始参数不一致");
		}
	}

	private static byte[] ReadMaskForCount(nint gpu)
	{
		return NvApiMaskProxy.Read(gpu);
	}

	private static int[] ComputeDeltas(IReadOnlyList<(int Mv, int Mhz)> stock, IReadOnlyList<(int Mv, int Mhz)> target, int anchorCount)
	{
		int[] array = new int[anchorCount];
		if (target.Count == 0)
		{
			return array;
		}
		int item = target[0].Mv;
		int item2 = target[target.Count - 1].Mv;
		for (int i = 1; i < anchorCount && i < stock.Count; i++)
		{
			int item3 = stock[i].Mv;
			int item4 = stock[i].Mhz;
			if (item3 < item || item3 > item2)
			{
				array[i] = 0;
				continue;
			}
			int num = NearestTargetMhz(target, item3, item4);
			array[i] = Math.Clamp((num - item4) * 1000, -1500000, 1500000);
		}
		return array;
	}

	private static IReadOnlyList<(int Mv, int Mhz)> ApplyVoltCap(IReadOnlyList<(int Mv, int Mhz)> curve, int capMv)
	{
		if (curve.Count < 2 || capMv <= 0)
		{
			return curve;
		}
		(int, int) tuple = curve[0];
		int num = int.MinValue;
		foreach (var item in curve)
		{
			if (item.Mv <= capMv && item.Mv > num)
			{
				tuple = item;
				(num, _) = item;
			}
		}
		bool flag = false;
		foreach (var item2 in curve)
		{
			if (item2.Mv > capMv && item2.Mhz > tuple.Item2)
			{
				flag = true;
				break;
			}
		}
		if (!flag)
		{
			return curve;
		}
		List<(int, int)> list = new List<(int, int)>(curve.Count);
		foreach (var item3 in curve)
		{
			list.Add((item3.Mv > capMv) ? (item3.Mv, Math.Min(item3.Mhz, tuple.Item2)) : item3);
		}
		return list;
	}

	private static int NearestTargetMhz(IReadOnlyList<(int Mv, int Mhz)> target, int mv, int fallbackMhz)
	{
		int result = fallbackMhz;
		int num = int.MaxValue;
		foreach (var item in target)
		{
			int num2 = Math.Abs(item.Mv - mv);
			if (num2 < num)
			{
				num = num2;
				result = item.Mhz;
			}
		}
		return result;
	}

	private NvidiaTuningProbe Cache(NvidiaTuningProbe probe, long now)
	{
		_cached = probe;
		_cachedAt = now;
		return probe;
	}

	private static void SaveState(NvidiaTuningProbe probe, NvidiaTuningResult result, int voltCapMv)
	{
		try
		{
			string stateFilePath = StateFilePath;
			Directory.CreateDirectory(Path.GetDirectoryName(stateFilePath) ?? throw new IOException("Missing path component."));
			var value = new
			{
				savedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss"),
				gpu = probe.GpuName,
				architecture = probe.Architecture,
				anchors = probe.AnchorCount,
				voltCapMv = voltCapMv,
				coreOffsetMhz = result.GraphicsDeltaKhz,
				memOffsetMhz = result.MemoryDeltaKhz,
				deltasKhz = result.AppliedDeltasKhz,
				verified = result.Verified
			};
			File.WriteAllText(stateFilePath, JsonSerializer.Serialize(value, new JsonSerializerOptions
			{
				WriteIndented = true
			}));
		}
		catch (Exception)
		{
		}
	}

	private static void ClearState()
	{
		try
		{
			if (File.Exists(StateFilePath))
			{
				File.Delete(StateFilePath);
			}
		}
		catch (Exception)
		{
		}
	}
}
