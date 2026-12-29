using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MaxTool.Core.Config;

namespace MaxTool.Core.Services;

public sealed class PowerPeripheralOptimizer : IDisposable
{
	private readonly record struct SettingAdjustment(string Key, Guid SubGroup, Guid Setting, uint Ac, uint Dc);

	public static readonly Guid ProcessorSubgroup = new Guid("54533251-82be-4824-96c1-47b60b740d00");

	public static readonly Guid EppPreferenceSettingA = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6863");

	public static readonly Guid EppPreferenceSettingB = new Guid("36687f9e-e3a5-4dbf-b1dc-15eb381c6864");

	public static readonly Guid MinimumProcessorThrottleSetting = new Guid("893dee8e-2bef-41e0-89c6-b55d0929964c");

	public static readonly Guid MaxFrequencySetting0 = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100");

	public static readonly Guid MaxFrequencySetting1 = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e101");

	public static readonly Guid MaxFrequencySetting2 = new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e102");

	public static readonly Guid CoreParkingFloorSetting = new Guid("0cc5b647-c1df-4637-891a-dec35c318583");

	public static readonly Guid HeteroPolicySetting = new Guid("7f2f5cfa-f10c-4823-b5e1-e93ae85f46b5");

	public static readonly Guid DiskSubgroup = new Guid("0012ee47-9041-4b5d-9b77-535fba8b1442");

	public static readonly Guid PrimaryNvmeTimeoutSetting = new Guid("d639518a-e56d-4345-8af2-b9f32fb26109");

	public static readonly Guid SecondaryNvmeTimeoutSetting = new Guid("d3d55efd-c1ff-424e-9dc3-441be7833010");

	public static readonly Guid AhciLinkPowerSetting = new Guid("0b2d69d7-a2a1-449c-9680-f91c70521c60");

	public static readonly Guid WirelessSubgroup = new Guid("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1");

	public static readonly Guid WirelessSavingsSetting = new Guid("12bbebe6-58d6-4636-95bb-3217ef867c1a");

	public static readonly Guid MultimediaSubgroup = new Guid("9596fb26-9850-41fd-ac3e-f7c3c00afd4b");

	public static readonly Guid VideoBiasSetting = new Guid("10778347-1370-4ee0-8bbd-33bdacaade49");

	public static readonly Guid VideoPlaybackSetting = new Guid("34c7b99f-9a6d-4b3c-8dc7-b6693b78cef4");

	private static readonly JsonSerializerOptions BackupSerializationOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	private readonly IPowerSchemeBackend _schemeApi;

	private readonly string _backupFile;

	private readonly object _syncRoot = new object();

	private SteadyEcoBackupDocument? _savedJournal;

	private SteadyEcoPowerOptions? _lastRequest;

	private int _globalCapMhz;

	private int _pluggedFreqMhz;

	private int _batteryFreqMhz;

	private bool _active;

	public bool IsApplied
	{
		get
		{
			lock (_syncRoot)
			{
				return _active;
			}
		}
	}

	public int CurrentCpuMaxFreqMhz
	{
		get
		{
			lock (_syncRoot)
			{
				return _globalCapMhz;
			}
		}
	}

	public (int AcMhz, int DcMhz) CurrentCpuFrequencyOptimization
	{
		get
		{
			lock (_syncRoot)
			{
				return (AcMhz: _pluggedFreqMhz, DcMhz: _batteryFreqMhz);
			}
		}
	}

	public string BackupFilePath => _backupFile;

	public PowerPeripheralOptimizer(IPowerSchemeBackend? backend = null, string? customBackupPath = null)
	{
		_schemeApi = backend ?? new Win32PowerSchemeBackend();
		_backupFile = (string.IsNullOrWhiteSpace(customBackupPath) ? Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "steady_eco_backup.json") : customBackupPath);
	}

	public (Guid Scheme, PowerSettingEntryBackup[] Entries) ReadCpuFrequencyBackup()
	{
		lock (_syncRoot)
		{
			SteadyEcoBackupDocument? steadyEcoBackupDocument = _savedJournal ?? ReadJournalFile();
			if (steadyEcoBackupDocument == null)
			{
				return (Scheme: Guid.Empty, Entries: Array.Empty<PowerSettingEntryBackup>());
			}
			SteadyEcoBackupDocument steadyEcoBackupDocument2 = CloneJournal(steadyEcoBackupDocument);
			return (Scheme: steadyEcoBackupDocument2.SchemeGuid, Entries: steadyEcoBackupDocument2.Entries.Where((PowerSettingEntryBackup e) => e.SettingGuid == MaxFrequencySetting0 || e.SettingGuid == MaxFrequencySetting1 || e.SettingGuid == MaxFrequencySetting2).ToArray());
		}
	}

	public bool SetCpuFrequencyOptimization(int acMhz, int dcMhz)
	{
		lock (_syncRoot)
		{
			int pluggedFreqMhz = _pluggedFreqMhz;
			int batteryFreqMhz = _batteryFreqMhz;
			_pluggedFreqMhz = ((acMhz > 0) ? Math.Clamp(acMhz, 800, 5500) : 0);
			_batteryFreqMhz = ((dcMhz > 0) ? Math.Clamp(dcMhz, 800, 5500) : 0);
			if (SyncStateCore())
			{
				return true;
			}
			_pluggedFreqMhz = pluggedFreqMhz;
			_batteryFreqMhz = batteryFreqMhz;
			return false;
		}
	}

	public bool ReconcileNow()
	{
		lock (_syncRoot)
		{
			return SyncStateCore();
		}
	}

	public Guid ActiveSchemeGuid()
	{
		try
		{
			return _schemeApi.GetActiveScheme();
		}
		catch
		{
			return Guid.Empty;
		}
	}

	public bool RecoverIfStaleBackupExists(int persistedCpuMaxFreqMhz = 0)
	{
		lock (_syncRoot)
		{
			_lastRequest = null;
			_globalCapMhz = 0;
			_active = false;
			bool flag = File.Exists(_backupFile);
			if (flag && !RestoreEverythingCore())
			{
				return false;
			}
			if (persistedCpuMaxFreqMhz <= 0)
			{
				return flag;
			}
			_globalCapMhz = Math.Clamp(persistedCpuMaxFreqMhz, 1600, 5500);
			if (SyncStateCore())
			{
				return true;
			}
			_globalCapMhz = 0;
			return false;
		}
	}

	public bool Apply(SteadyEcoPowerOptions options)
	{
		lock (_syncRoot)
		{
			if (!options.EnableCpuCoreEco && !options.EnablePeripheralEco)
			{
				_lastRequest = null;
				SyncStateCore();
				return false;
			}
			SteadyEcoPowerOptions? lastRequest = _lastRequest;
			_lastRequest = options;
			if (SyncStateCore() && _active)
			{
				return true;
			}
			_lastRequest = lastRequest;
			return false;
		}
	}

	public bool SetCpuMaxFreqMhz(int mhz)
	{
		lock (_syncRoot)
		{
			int globalCapMhz = _globalCapMhz;
			_globalCapMhz = ((mhz > 0) ? Math.Clamp(mhz, 1600, 5500) : 0);
			if (SyncStateCore())
			{
				return true;
			}
			_globalCapMhz = globalCapMhz;
			return false;
		}
	}

	public bool Restore()
	{
		lock (_syncRoot)
		{
			_lastRequest = null;
			if (_globalCapMhz > 0 || _pluggedFreqMhz > 0 || _batteryFreqMhz > 0)
			{
				return SyncStateCore();
			}
			return RestoreEverythingCore();
		}
	}

	public void Dispose()
	{
		Restore();
	}

	private bool SyncStateCore()
	{
		SettingAdjustment[] array = ComposeTargets();
		bool flag = NeedsOverlay();
		if (array.Length == 0 && !flag)
		{
			return RestoreEverythingCore();
		}
		try
		{
			Guid activeScheme = _schemeApi.GetActiveScheme();
			if (activeScheme == Guid.Empty)
			{
				return false;
			}
			_active = false;
			if (!EnsureJournalCore(activeScheme, out SteadyEcoBackupDocument? journal))
			{
				return false;
			}
			bool healthy = true;
			RememberOverlay(journal, flag, ref healthy);
			RememberOriginalValues(journal, activeScheme, array, ref healthy);
			if (!PersistJournalIfChanged(journal))
			{
				return false;
			}
			_savedJournal = journal;
			HashSet<string> hashSet = new HashSet<string>(array.Select((SettingAdjustment t) => t.Key), StringComparer.OrdinalIgnoreCase);
			HashSet<string> hashSet2 = new HashSet<string>(journal.Entries.Select((PowerSettingEntryBackup e) => e.Key), StringComparer.OrdinalIgnoreCase);
			bool flag2 = false;
			List<PowerSettingEntryBackup> list = new List<PowerSettingEntryBackup>();
			foreach (PowerSettingEntryBackup entry in journal.Entries)
			{
				if (!hashSet.Contains(entry.Key))
				{
					if (WriteSettingChecked(activeScheme, entry.SubGroupGuid, entry.SettingGuid, entry.OriginalAcValue, entry.OriginalDcValue, out bool changed))
					{
						flag2 |= changed;
						list.Add(entry);
					}
					else
					{
						healthy = false;
					}
				}
			}
			bool flag3 = !flag;
			if (flag && journal.HasOriginalOverlayScheme)
			{
				flag3 = ApplyOverlayChecked(Guid.Empty);
			}
			if (!flag3)
			{
				healthy = false;
			}
			bool flag4 = array.Length != 0;
			SettingAdjustment[] array2 = array;
			for (int i = 0; i < array2.Length; i++)
			{
				SettingAdjustment settingAdjustment = array2[i];
				if (!hashSet2.Contains(settingAdjustment.Key) || (flag && !flag3 && settingAdjustment.SubGroup == ProcessorSubgroup) || !WriteSettingChecked(activeScheme, settingAdjustment.SubGroup, settingAdjustment.Setting, settingAdjustment.Ac, settingAdjustment.Dc, out bool changed))
				{
					healthy = false;
					flag4 = false;
				}
				else
				{
					flag2 |= changed;
				}
			}
			if (flag2 || journal.ActivationPending)
			{
				if (!healthy || _schemeApi.GetActiveScheme() != activeScheme || !_schemeApi.ActivateScheme(activeScheme) || _schemeApi.GetActiveScheme() != activeScheme)
				{
					return false;
				}
				if (!SetActivationPending(activeScheme, false)) return false;
			}
			bool flag5 = false;
			if (!flag && journal.HasOriginalOverlayScheme)
			{
				flag5 = ApplyOverlayChecked(journal.OriginalOverlaySchemeGuid);
				if (!flag5)
				{
					healthy = false;
				}
			}
			if (list.Count > 0 || flag5)
			{
				SteadyEcoBackupDocument steadyEcoBackupDocument = CloneJournal(journal);
				HashSet<string> dropKeys = new HashSet<string>(list.Select((PowerSettingEntryBackup e) => e.Key), StringComparer.OrdinalIgnoreCase);
				steadyEcoBackupDocument.Entries.RemoveAll((PowerSettingEntryBackup e) => dropKeys.Contains(e.Key));
				if (flag5)
				{
					steadyEcoBackupDocument.HasOriginalOverlayScheme = false;
				}
				if (!SaveJournalAtomic(steadyEcoBackupDocument))
				{
					return false;
				}
				_savedJournal = steadyEcoBackupDocument;
			}
			SteadyEcoPowerOptions? lastRequest = _lastRequest;
			_active = (((object?)lastRequest != null && lastRequest.EnableCpuCoreEco) || (_lastRequest?.EnablePeripheralEco ?? false)) && flag4 && healthy;
			return healthy;
		}
		catch
		{
			return false;
		}
	}

	private bool EnsureJournalCore(Guid scheme, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SteadyEcoBackupDocument? journal)
	{
		if (_savedJournal == null)
		{
			_savedJournal = ReadJournalFile();
		}
		if (_savedJournal == null && File.Exists(_backupFile))
		{
			journal = null;
			return false;
		}
		SteadyEcoBackupDocument? savedJournal = _savedJournal;
		if (savedJournal != null && savedJournal.SchemeGuid != scheme)
		{
			if (!ReplayOriginalValues(savedJournal) || !RemoveJournalFile())
			{
				journal = null;
				return false;
			}
			_savedJournal = null;
		}
		journal = ((_savedJournal == null) ? new SteadyEcoBackupDocument
		{
			SchemeGuid = scheme,
			CapturedAtUtc = DateTime.UtcNow
		} : CloneJournal(_savedJournal));
		return true;
	}

	private void RememberOverlay(SteadyEcoBackupDocument journal, bool wantsOverlay, ref bool healthy)
	{
		if (wantsOverlay && !journal.HasOriginalOverlayScheme)
		{
			if (_schemeApi.TryGetOverlayScheme(out var overlayScheme))
			{
				journal.OriginalOverlaySchemeGuid = overlayScheme;
				journal.HasOriginalOverlayScheme = true;
			}
			else
			{
				healthy = false;
			}
		}
	}

	private void RememberOriginalValues(SteadyEcoBackupDocument journal, Guid scheme, SettingAdjustment[] targets, ref bool healthy)
	{
		HashSet<string> hashSet = new HashSet<string>(journal.Entries.Select((PowerSettingEntryBackup e) => e.Key), StringComparer.OrdinalIgnoreCase);
		for (int i = 0; i < targets.Length; i++)
		{
			SettingAdjustment settingAdjustment = targets[i];
			if (hashSet.Add(settingAdjustment.Key))
			{
				if (_schemeApi.TryReadAcDcValues(scheme, settingAdjustment.SubGroup, settingAdjustment.Setting, out var acValue, out var dcValue))
				{
					journal.Entries.Add(new PowerSettingEntryBackup
					{
						Key = settingAdjustment.Key,
						SubGroupGuid = settingAdjustment.SubGroup,
						SettingGuid = settingAdjustment.Setting,
						OriginalAcValue = acValue,
						OriginalDcValue = dcValue
					});
				}
				else
				{
					healthy = false;
				}
			}
		}
	}

	private bool PersistJournalIfChanged(SteadyEcoBackupDocument candidate)
	{
		if (_savedJournal == null || !File.Exists(_backupFile) || candidate.HasOriginalOverlayScheme != _savedJournal.HasOriginalOverlayScheme || candidate.Entries.Count != _savedJournal.Entries.Count)
		{
			return SaveJournalAtomic(candidate);
		}
		return true;
	}

	private bool WriteSettingChecked(Guid scheme, Guid subGroup, Guid setting, uint ac, uint dc, out bool changed)
	{
		changed = false;
		if (!_schemeApi.TryReadAcDcValues(scheme, subGroup, setting, out var acValue, out var dcValue))
		{
			return false;
		}
		if (acValue == ac && dcValue == dc)
		{
			return true;
		}
		// Keep the activation debt even if a two-slot backend partially writes and fails.
		if (!SetActivationPending(scheme, true)) return false;
		changed = true;
		if (!_schemeApi.TryWriteAcDcValues(scheme, subGroup, setting, ac, dc))
		{
			return false;
		}
		return _schemeApi.TryReadAcDcValues(scheme, subGroup, setting, out acValue, out dcValue) &&
			acValue == ac && dcValue == dc;
	}

	private bool SetActivationPending(Guid scheme, bool pending)
	{
		SteadyEcoBackupDocument? journal = _savedJournal;
		if (journal == null || journal.SchemeGuid != scheme) return false;
		if (journal.ActivationPending == pending) return true;
		bool previous = journal.ActivationPending;
		journal.ActivationPending = pending;
		if (SaveJournalAtomic(journal)) return true;
		journal.ActivationPending = previous;
		return false;
	}

	private bool ApplyOverlayChecked(Guid wanted)
	{
		if (_schemeApi.TryGetOverlayScheme(out var overlayScheme) && overlayScheme == wanted)
		{
			return true;
		}
		if (!_schemeApi.TrySetOverlayScheme(wanted))
		{
			return false;
		}
		if (_schemeApi.TryGetOverlayScheme(out var overlayScheme2))
		{
			return overlayScheme2 == wanted;
		}
		return false;
	}

	private bool RestoreEverythingCore()
	{
		_active = false;
		bool flag = File.Exists(_backupFile);
		SteadyEcoBackupDocument? steadyEcoBackupDocument = _savedJournal ?? ReadJournalFile();
		if (steadyEcoBackupDocument == null)
		{
			return !flag;
		}
		_savedJournal = steadyEcoBackupDocument;
		if (!ReplayOriginalValues(steadyEcoBackupDocument))
		{
			return false;
		}
		if (!RemoveJournalFile())
		{
			return false;
		}
		_savedJournal = null;
		_lastRequest = null;
		return true;
	}

	private bool ReplayOriginalValues(SteadyEcoBackupDocument savedDoc)
	{
		if (savedDoc.SchemeGuid == Guid.Empty || savedDoc.Entries == null)
		{
			return false;
		}
		try
		{
			bool flag = true;
			bool flag2 = false;
			foreach (PowerSettingEntryBackup entry in savedDoc.Entries)
			{
				bool flag3 = WriteSettingChecked(savedDoc.SchemeGuid, entry.SubGroupGuid, entry.SettingGuid, entry.OriginalAcValue, entry.OriginalDcValue, out bool changed);
				flag = flag && flag3;
				flag2 |= changed;
			}
			if (flag2 || savedDoc.ActivationPending)
			{
				if (_schemeApi.GetActiveScheme() == savedDoc.SchemeGuid)
				{
					bool activated = _schemeApi.ActivateScheme(savedDoc.SchemeGuid) && _schemeApi.GetActiveScheme() == savedDoc.SchemeGuid;
					flag &= activated;
					if (activated && flag) flag &= SetActivationPending(savedDoc.SchemeGuid, false);
				}
				else if (flag)
				{
					// Restoring an inactive plan must not switch the user's active plan.
					flag &= SetActivationPending(savedDoc.SchemeGuid, false);
				}
			}
			if (savedDoc.HasOriginalOverlayScheme && _schemeApi.GetActiveScheme() == savedDoc.SchemeGuid)
			{
				flag &= ApplyOverlayChecked(savedDoc.OriginalOverlaySchemeGuid);
			}
			return flag;
		}
		catch
		{
			return false;
		}
	}

	private bool NeedsOverlay()
	{
		SteadyEcoPowerOptions? lastRequest = _lastRequest;
		if (((object?)lastRequest == null || !lastRequest.EnableCpuCoreEco) && _globalCapMhz <= 0 && _pluggedFreqMhz <= 0)
		{
			return _batteryFreqMhz > 0;
		}
		return true;
	}

	private SettingAdjustment[] ComposeTargets()
	{
		List<SettingAdjustment> list = new List<SettingAdjustment>(8);
		bool num = _lastRequest?.EnableCpuCoreEco ?? false;
		bool flag = _lastRequest?.EnablePeripheralEco ?? false;
		bool flag2 = _pluggedFreqMhz > 0 || _batteryFreqMhz > 0;
		bool flag3 = _globalCapMhz > 0;
		uint num2 = (flag3 ? ((uint)_globalCapMhz) : 0u);
		if (num || flag3 || flag2)
		{
			list.Add(new SettingAdjustment("cpu_throttle_min", ProcessorSubgroup, MinimumProcessorThrottleSetting, 5u, 5u));
		}
		if (flag2)
		{
			uint pluggedFreqMhz = (uint)_pluggedFreqMhz;
			uint batteryFreqMhz = (uint)_batteryFreqMhz;
			list.Add(new SettingAdjustment("cpu_freq_max0", ProcessorSubgroup, MaxFrequencySetting0, pluggedFreqMhz, batteryFreqMhz));
			list.Add(new SettingAdjustment("cpu_freq_max1", ProcessorSubgroup, MaxFrequencySetting1, pluggedFreqMhz, batteryFreqMhz));
			list.Add(new SettingAdjustment("cpu_freq_max2", ProcessorSubgroup, MaxFrequencySetting2, pluggedFreqMhz, batteryFreqMhz));
		}
		else if (flag3)
		{
			list.Add(new SettingAdjustment("cpu_freq_max0", ProcessorSubgroup, MaxFrequencySetting0, num2, num2));
			list.Add(new SettingAdjustment("cpu_freq_max1", ProcessorSubgroup, MaxFrequencySetting1, num2, num2));
		}
		if (num && (object?)_lastRequest != null)
		{
			uint ac = (uint)Math.Clamp(_lastRequest.CpuEppIndex, 45, 95);
			uint dc = (uint)Math.Clamp(Math.Max(_lastRequest.CpuEppIndex, 75), 45, 95);
			list.Add(new SettingAdjustment("cpu_epp0", ProcessorSubgroup, EppPreferenceSettingA, ac, dc));
			list.Add(new SettingAdjustment("cpu_epp1", ProcessorSubgroup, EppPreferenceSettingB, ac, dc));
			if (_lastRequest.TopologyKind == CpuTopologyKind.HybridBigLittle)
			{
				list.Add(new SettingAdjustment("cpu_hetero_policy", ProcessorSubgroup, HeteroPolicySetting, 4u, 4u));
			}
		}
		if (flag)
		{
			list.Add(new SettingAdjustment("media_quality_bias", MultimediaSubgroup, VideoBiasSetting, 0u, 0u));
			list.Add(new SettingAdjustment("media_play_policy", MultimediaSubgroup, VideoPlaybackSetting, 2u, 2u));
		}
		return list.ToArray();
	}

	private SteadyEcoBackupDocument? ReadJournalFile()
	{
		if (!File.Exists(_backupFile))
		{
			return null;
		}
		try
		{
			return JsonSerializer.Deserialize<SteadyEcoBackupDocument>(File.ReadAllText(_backupFile), BackupSerializationOptions);
		}
		catch
		{
			return null;
		}
	}

	private bool SaveJournalAtomic(SteadyEcoBackupDocument savedDoc)
	{
		string text = _backupFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			string? directoryName = Path.GetDirectoryName(_backupFile);
			if (!string.IsNullOrWhiteSpace(directoryName))
			{
				Directory.CreateDirectory(directoryName);
			}
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
			{
				JsonSerializer.Serialize(fileStream, savedDoc, BackupSerializationOptions);
				fileStream.Flush(flushToDisk: true);
			}
			SteadyEcoBackupDocument? steadyEcoBackupDocument = JsonSerializer.Deserialize<SteadyEcoBackupDocument>(File.ReadAllText(text), BackupSerializationOptions);
			if (steadyEcoBackupDocument == null || steadyEcoBackupDocument.SchemeGuid != savedDoc.SchemeGuid || steadyEcoBackupDocument.Entries.Count != savedDoc.Entries.Count || steadyEcoBackupDocument.HasOriginalOverlayScheme != savedDoc.HasOriginalOverlayScheme)
			{
				return false;
			}
			File.Move(text, _backupFile, overwrite: true);
			return true;
		}
		catch
		{
			return false;
		}
		finally
		{
			try
			{
				File.Delete(text);
			}
			catch
			{
			}
		}
	}

	private bool RemoveJournalFile()
	{
		try
		{
			if (File.Exists(_backupFile))
			{
				File.Delete(_backupFile);
			}
			return !File.Exists(_backupFile);
		}
		catch
		{
			return false;
		}
	}

	private static SteadyEcoBackupDocument CloneJournal(SteadyEcoBackupDocument originalDoc)
	{
		return new SteadyEcoBackupDocument
		{
			SchemeGuid = originalDoc.SchemeGuid,
			ActivationPending = originalDoc.ActivationPending,
			CapturedAtUtc = originalDoc.CapturedAtUtc,
			HasOriginalOverlayScheme = originalDoc.HasOriginalOverlayScheme,
			OriginalOverlaySchemeGuid = originalDoc.OriginalOverlaySchemeGuid,
			Entries = originalDoc.Entries.ToList()
		};
	}
}
