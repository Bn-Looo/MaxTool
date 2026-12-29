using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using MaxTool.Core.Config;

namespace MaxTool.Core.Services;

public sealed class GpuPowerEstimator
{
	private sealed class ModelDocument
	{
		public string MachineKey { get; set; } = "";


		public string SavedAtUtc { get; set; } = "";


		public double KCpu { get; set; }

		public double KGpu { get; set; }

		public double FloorWatts { get; set; }

		public Dictionary<string, double> SlotFloors { get; set; } = new Dictionary<string, double>();

	}

	private const double ForgettingFactor = 0.995;

	private const double MinWeightForCalibration = 60.0;

	private const int GpuIdleUsageMaxPercent = 5;

	private const int GpuIdleClockMaxMhz = 900;

	private const double SlopeShrink = 1E-06;

	private const double GfxClockCeilingMhz = 2900.0;

	private const double GfxIdleClockMhz = 800.0;

	private const int SlotWindow = 48;

	private const int SlotPercentile = 10;

	private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
	{
		WriteIndented = true
	};

	private static int _diagTick;

	private double _w;

	private double _sx;

	private double _sy;

	private double _sxx;

	private double _sxy;

	private double _floorWatts;

	private double _kCpu;

	private double _kGpu;

	private double _smoothedGpuWatts;

	private double _smoothedCpuWatts;

	private long _lastSampleTickMs;

	private const long SampleFreshnessMs = 8000L;

	private double _minAsicSeen = double.MaxValue;

	private bool _calibrated;

	private bool _dirty;

	private bool _frozen;

	private int _samplesSinceSave;

	private int _tdpWatts = 45;

	private string _machineKey = "unknown";

	private readonly object _sync = new object();

	private readonly Dictionary<string, List<double>> _slotSamples = new Dictionary<string, List<double>>(StringComparer.Ordinal);

	public double EstimatedGpuWatts
	{
		get
		{
			lock (_sync)
			{
				if (_lastSampleTickMs <= 0 || Environment.TickCount64 - _lastSampleTickMs > SampleFreshnessMs)
				{
					return 0.0;
				}
				return _smoothedGpuWatts;
			}
		}
	}

	public double EstimatedCpuDynamicWatts
	{
		get
		{
			lock (_sync)
			{
				if (_lastSampleTickMs <= 0 || Environment.TickCount64 - _lastSampleTickMs > SampleFreshnessMs)
				{
					return 0.0;
				}
				return _smoothedCpuWatts;
			}
		}
	}

	public bool IsCalibrated
	{
		get
		{
			lock (_sync)
			{
				return _calibrated && _floorWatts > 0.0;
			}
		}
	}

	public double FloorWatts
	{
		get
		{
			lock (_sync)
			{
				return _floorWatts;
			}
		}
	}

	public double CpuCoeffWattsPerGhz
	{
		get
		{
			lock (_sync)
			{
				return _kCpu;
			}
		}
	}

	public double GpuCoeffWattsPerGhz
	{
		get
		{
			lock (_sync)
			{
				return _kGpu;
			}
		}
	}

	public void Initialize(string machineKey, int tdpWatts)
	{
		lock (_sync)
		{
			_machineKey = (string.IsNullOrWhiteSpace(machineKey) ? "unknown" : machineKey.Trim());
			_tdpWatts = Math.Clamp(tdpWatts, 8, 120);
			_kCpu = Math.Clamp(23.7 * (double)_tdpWatts / 45.0, 8.0, 35.0);
			_kGpu = Math.Clamp(14.0 * (double)_tdpWatts / 45.0, 4.0, 30.0);
			_floorWatts = 0.0;
			ModelDocument? modelDocument = TryLoadModel();
			if (modelDocument == null)
			{
				LogDiag($"INIT key={_machineKey} tdp={_tdpWatts} prior kCpu={_kCpu:F2} kGpu={_kGpu:F2}");
				return;
			}
			_kCpu = modelDocument.KCpu;
			_kGpu = ((modelDocument.KGpu > 0.0) ? modelDocument.KGpu : _kGpu);
			_floorWatts = modelDocument.FloorWatts;
			_calibrated = _floorWatts > 0.0;
			_frozen = _calibrated;
			_slotSamples.Clear();
			foreach (KeyValuePair<string, double> slotFloor in modelDocument.SlotFloors)
			{
				_slotSamples[slotFloor.Key] = new List<double> { slotFloor.Value };
			}
			LogDiag($"LOAD key={_machineKey} kCpu={_kCpu:F2} kGpu={_kGpu:F2} floor={_floorWatts:F2} slots={_slotSamples.Count}");
		}
	}

	public void Update(int asicWatts, int gpuUsagePercent, int gfxClockMhz, int cpuUsagePercent, int cpuClockMhz, int refreshRateHz, int screenWidth = 0, int screenHeight = 0)
	{
		if (asicWatts <= 0 || asicWatts > 400)
		{
			return;
		}
		lock (_sync)
		{
			if ((double)asicWatts < _minAsicSeen)
			{
				_minAsicSeen = asicWatts;
			}
			double x = (double)Math.Clamp(cpuUsagePercent, 0, 100) / 100.0 * ((double)Math.Clamp(cpuClockMhz, 0, 6000) / 1000.0);
			double num = Math.Max(1.0, 2100.0);
			double num2 = Math.Clamp(((double)Math.Clamp(gfxClockMhz, 0, 4000) - 800.0) / num, 0.0, 1.0);
			double num3 = (double)Math.Clamp(gpuUsagePercent, 0, 100) / 100.0;
			if (num3 > num2)
			{
				num2 = num3;
			}
			bool flag = gpuUsagePercent <= 5 && gfxClockMhz <= 900;
			if (flag)
			{
				Accumulate(asicWatts, x);
				SolveFit();
			}
			UpdateSlotFloor(asicWatts, x, gpuUsagePercent, cpuUsagePercent, refreshRateHz, screenWidth, screenHeight);
			Estimate(asicWatts, x, num2, flag, refreshRateHz, screenWidth, screenHeight);
			if (_dirty && ++_samplesSinceSave >= 40)
			{
				TrySaveModel();
			}
		}
	}

	private void Accumulate(double asicWatts, double x)
	{
		_w = _w * 0.995 + 1.0;
		_sx = _sx * 0.995 + x;
		_sy = _sy * 0.995 + asicWatts;
		_sxx = _sxx * 0.995 + x * x;
		_sxy = _sxy * 0.995 + x * asicWatts;
	}

	private void SolveFit()
	{
		if (_frozen || _w < 60.0)
		{
			return;
		}
		double num = _sx / _w;
		double num2 = _sy / _w;
		double num3 = Math.Sqrt(Math.Max(0.0, _sxx / _w - num * num));
		if (num3 < 0.15)
		{
			return;
		}
		double num4 = _sxx / _w - num * num;
		double num5 = (_sxy / _w - num * num2) / (num4 + 1E-06);
		double num6 = num2 - num5 * num;
		if (!double.IsNaN(num5) && !double.IsNaN(num6))
		{
			double val = ((_minAsicSeen > 0.0 && _minAsicSeen < double.MaxValue) ? (_minAsicSeen * 0.95) : 40.0);
			double kCpu = _kCpu;
			double floorWatts = _floorWatts;
			_kCpu = Math.Clamp(num5, 1.0, 35.0);
			_floorWatts = Math.Clamp(num6, 1.0, Math.Max(val, 2.0));
			_calibrated = true;
			if (_w >= 150.0)
			{
				_frozen = true;
				LogDiag($"FROZEN kCpu={_kCpu:F2} floor={_floorWatts:F2}");
			}
			if (Math.Abs(_kCpu - kCpu) > 0.01 || Math.Abs(_floorWatts - floorWatts) > 0.01)
			{
				_dirty = true;
				LogDiag($"CAL kCpu={_kCpu:F2} kGpu={_kGpu:F2} floor={_floorWatts:F2} stdX={num3:F3} n={_w:F0}");
			}
		}
	}

	private static string SlotKey(int refreshRateHz, int screenWidth, int screenHeight)
	{
		int num = (int)Math.Round((double)Math.Clamp(refreshRateHz, 30, 240) / 30.0) * 30;
		int value = ((screenWidth > 0) ? screenWidth : 0);
		int value2 = ((screenHeight > 0) ? screenHeight : 0);
		return $"{num.ToString(CultureInfo.InvariantCulture)}|{value}x{value2}";
	}

	private void UpdateSlotFloor(double asicWatts, double x, int gpuUsagePercent, int cpuUsagePercent, int refreshRateHz, int screenWidth, int screenHeight)
	{
		if (!IsCalibrated || gpuUsagePercent > 5 || cpuUsagePercent > 10)
		{
			return;
		}
		double num = asicWatts - _kCpu * x;
		if (!(num <= 0.0))
		{
			string key = SlotKey(refreshRateHz, screenWidth, screenHeight);
			if (!_slotSamples.TryGetValue(key, out List<double>? value))
			{
				value = new List<double>(49);
				_slotSamples[key] = value;
			}
			value.Add(num);
			if (value.Count > 48)
			{
				value.RemoveAt(0);
			}
			_dirty = true;
		}
	}

	private double SlotFloor(string key)
	{
		if (!_slotSamples.TryGetValue(key, out List<double>? value) || value.Count == 0)
		{
			return 0.0;
		}
		List<double> list = new List<double>(value);
		list.Sort();
		int value2 = (int)Math.Floor(0.1 * (double)(list.Count - 1));
		return list[Math.Clamp(value2, 0, list.Count - 1)];
	}

	private void Estimate(double asicWatts, double x, double gpuLoad, bool gpuLooksIdle, int refreshRateHz, int screenWidth, int screenHeight)
	{
		double num = _floorWatts;
		double num2 = SlotFloor(SlotKey(refreshRateHz, screenWidth, screenHeight));
		if (num2 > 0.0)
		{
			num = num2 * 0.7 + _floorWatts * 0.3;
		}
		if (!IsCalibrated)
		{
			num = ((_minAsicSeen < double.MaxValue) ? (_minAsicSeen * 0.4) : 0.0);
		}
		double num3 = Math.Max(0.0, asicWatts - num);
		double num4 = _kCpu * x;
		double num5 = _kGpu * gpuLoad;
		double num6 = num4 + num5;
		if (num6 <= 1E-06)
		{
			num4 = 1.0;
			num5 = 0.0;
			num6 = 1.0;
		}
		double num7 = num3 * (num4 / num6);
		double num8 = num3 * (num5 / num6);
		if (gpuLooksIdle)
		{
			num8 = 0.0;
			num7 = num3;
		}
		_smoothedCpuWatts = ((_smoothedCpuWatts <= 0.0) ? num7 : (_smoothedCpuWatts * 0.75 + num7 * 0.25));
		_smoothedGpuWatts = ((_smoothedGpuWatts < 0.0) ? num8 : (_smoothedGpuWatts * 0.75 + num8 * 0.25));
		_lastSampleTickMs = Environment.TickCount64;
	}

	private static string ModelPath()
	{
		return Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "gpu-est-model.json");
	}

	private ModelDocument? TryLoadModel()
	{
		try
		{
			string path = ModelPath();
			if (!File.Exists(path))
			{
				return null;
			}
			ModelDocument? modelDocument = JsonSerializer.Deserialize<ModelDocument>(File.ReadAllText(path), JsonOptions);
			if (modelDocument == null || !string.Equals(modelDocument.MachineKey, _machineKey, StringComparison.OrdinalIgnoreCase))
			{
				LogDiag($"LOAD skipped: stored key '{modelDocument?.MachineKey}' != '{_machineKey}'");
				return null;
			}
			if (modelDocument.KCpu <= 0.0 || modelDocument.FloorWatts <= 0.0)
			{
				return null;
			}
			return modelDocument;
		}
		catch (Exception ex)
		{
			LogDiag("LOAD failed: " + ex.GetType().Name);
			return null;
		}
	}

	private void TrySaveModel()
	{
		try
		{
			if (!IsCalibrated)
			{
				return;
			}
			ModelDocument modelDocument = new ModelDocument
			{
				MachineKey = _machineKey,
				SavedAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
				KCpu = Math.Round(_kCpu, 3),
				KGpu = Math.Round(_kGpu, 3),
				FloorWatts = Math.Round(_floorWatts, 3)
			};
			foreach (KeyValuePair<string, List<double>> slotSample in _slotSamples)
			{
				double num = SlotFloor(slotSample.Key);
				if (num > 0.0)
				{
					modelDocument.SlotFloors[slotSample.Key] = Math.Round(num, 3);
				}
			}
			string contents = JsonSerializer.Serialize(modelDocument, JsonOptions);
			File.WriteAllText(ModelPath(), contents);
			_dirty = false;
			_samplesSinceSave = 0;
			LogDiag($"SAVE key={_machineKey} kCpu={_kCpu:F2} kGpu={_kGpu:F2} floor={_floorWatts:F2} slots={_slotSamples.Count}");
		}
		catch (Exception ex)
		{
			LogDiag("SAVE failed: " + ex.GetType().Name);
		}
	}

	private static void LogDiag(string line)
	{
		if (Environment.GetEnvironmentVariable("MAXTOOL_DEBUG_GPU_EST") != "1")
		{
			return;
		}
		try
		{
			string text = Path.Combine(MaxToolPaths.ResolveAppDataRoot(), "gpu-est-debug.log");
			if (File.Exists(text) && new FileInfo(text).Length > 524288)
			{
				File.WriteAllText(text, string.Empty);
			}
			File.AppendAllText(text, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
		}
		catch
		{
		}
	}

	public void TraceIfDue(double asicWatts, double gpuEstimateWatts, double cpuEstimateWatts, int gpuUsagePercent, int gfxClockMhz, int cpuUsagePercent, int refreshRateHz, int screenWidth, int screenHeight)
	{
		if (Interlocked.Increment(ref _diagTick) % 10 == 0)
		{
			double value;
			double kCpu;
			double kGpu;
			double floorWatts;
			bool value2;
			lock (_sync)
			{
				value = SlotFloor(SlotKey(refreshRateHz, screenWidth, screenHeight));
				kCpu = _kCpu;
				kGpu = _kGpu;
				floorWatts = _floorWatts;
				value2 = _calibrated && _floorWatts > 0.0;
			}
			LogDiag($"EST asic={asicWatts:F0} gpu={gpuEstimateWatts:F1} cpu={cpuEstimateWatts:F1} gpuUse={gpuUsagePercent}% gfx={gfxClockMhz}MHz cpuUse={cpuUsagePercent}% hz={refreshRateHz} {screenWidth}x{screenHeight} kCpu={kCpu:F2} kGpu={kGpu:F2} floor={floorWatts:F2} slotFloor={value:F2} cal={value2}");
		}
	}
}
