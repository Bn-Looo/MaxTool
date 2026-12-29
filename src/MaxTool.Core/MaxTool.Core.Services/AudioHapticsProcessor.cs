using System;

namespace MaxTool.Core.Services;

public sealed class AudioHapticsProcessor
{
	public const int FftSize = 8192;

	public const int HopSize = 4096;

	private const double NoiseGateFloor = 0.012;

	private const double AttackCoeff = 0.62;

	private const double DecayCoeff = 0.24;

	private static readonly float[] HannWindow = BuildHannWindow(8192);

	private readonly float[] _ring = new float[8192];

	private readonly double[] _real = new double[8192];

	private readonly double[] _imag = new double[8192];

	private int _ringWrite;

	private int _samplesSinceLastFft;

	private double _envLow;

	private double _envHigh;

	public int SampleRate { get; set; } = 48000;


	public int IntensityPercent { get; set; } = 55;


	public int LowMinHz { get; set; } = 20;


	public int LowMaxHz { get; set; } = 100;


	public int HighMinHz { get; set; } = 100;


	public int HighMaxHz { get; set; } = 350;


	public void Reset()
	{
		Array.Clear(_ring, 0, _ring.Length);
		_ringWrite = 0;
		_samplesSinceLastFft = 0;
		_envLow = 0.0;
		_envHigh = 0.0;
	}

	public bool ProcessMonoSamples(ReadOnlySpan<float> monoSamples, out AudioHapticsMotorOutput output)
	{
		output = default(AudioHapticsMotorOutput);
		bool result = false;
		for (int i = 0; i < monoSamples.Length; i++)
		{
			float num = monoSamples[i];
			_ring[_ringWrite] = (float.IsFinite(num) ? Math.Clamp(num, -1f, 1f) : 0f);
			_ringWrite = (_ringWrite + 1) & 0x1FFF;
			_samplesSinceLastFft++;
			if (_samplesSinceLastFft >= 4096)
			{
				_samplesSinceLastFft = 0;
				output = ComputeFrame();
				result = true;
			}
		}
		return result;
	}

	public AudioHapticsMotorOutput DecayTowardZero()
	{
		_envLow *= 0.76;
		_envHigh *= 0.76;
		if (_envLow < 0.005)
		{
			_envLow = 0.0;
		}
		if (_envHigh < 0.005)
		{
			_envHigh = 0.0;
		}
		return ToMotorOutput(_envLow, _envHigh);
	}

	private AudioHapticsMotorOutput ComputeFrame()
	{
		int num = _ringWrite;
		for (int i = 0; i < 8192; i++)
		{
			_real[i] = _ring[num] * HannWindow[i];
			_imag[i] = 0.0;
			num = (num + 1) & 0x1FFF;
		}
		FftInPlace(_real, _imag);
		double binHz = (double)Math.Clamp(SampleRate, 8000, 192000) / 8192.0;
		double norm = 0.00048828125;
		double energy = MeasureBandPeakRms(LowMinHz, LowMaxHz, binHz, norm);
		double energy2 = MeasureBandPeakRms(HighMinHz, HighMaxHz, binHz, norm);
		double target = ApplyGateAndCompress(energy);
		double target2 = ApplyGateAndCompress(energy2);
		_envLow = SmoothEnvelope(_envLow, target);
		_envHigh = SmoothEnvelope(_envHigh, target2);
		return ToMotorOutput(_envLow, _envHigh);
	}

	private double MeasureBandPeakRms(int minHz, int maxHz, double binHz, double norm)
	{
		int num = Math.Clamp((int)Math.Floor((double)minHz / binHz), 1, 4095);
		int num2 = Math.Clamp((int)Math.Ceiling((double)maxHz / binHz), num, 4095);
		double num3 = 0.0;
		double num4 = 0.0;
		int num5 = 0;
		for (int i = num; i <= num2; i++)
		{
			double num6 = Math.Sqrt(_real[i] * _real[i] + _imag[i] * _imag[i]) * norm;
			num3 += num6 * num6;
			if (num6 > num4)
			{
				num4 = num6;
			}
			num5++;
		}
		if (num5 == 0)
		{
			return 0.0;
		}
		return Math.Sqrt(num3 / (double)num5) * 0.65 + num4 * 0.35;
	}

	private static double ApplyGateAndCompress(double energy)
	{
		if (energy <= 0.012)
		{
			return 0.0;
		}
		return Math.Clamp(Math.Pow((energy - 0.012) * 4.2, 0.78), 0.0, 1.0);
	}

	private static double SmoothEnvelope(double prev, double target)
	{
		double num = ((target > prev) ? 0.62 : 0.24);
		double num2 = prev + (target - prev) * num;
		if (!(num2 < 0.004))
		{
			return Math.Clamp(num2, 0.0, 1.0);
		}
		return 0.0;
	}

	private AudioHapticsMotorOutput ToMotorOutput(double lowNorm, double highNorm)
	{
		double num = (double)Math.Clamp(IntensityPercent, 0, 100) / 100.0;
		ushort leftMotor = (ushort)Math.Clamp((int)Math.Round(lowNorm * num * 65535.0), 0, 65535);
		ushort rightMotor = (ushort)Math.Clamp((int)Math.Round(highNorm * num * 65535.0), 0, 65535);
		return new AudioHapticsMotorOutput(leftMotor, rightMotor, Math.Round(lowNorm, 3), Math.Round(highNorm, 3));
	}

	private static float[] BuildHannWindow(int n)
	{
		float[] array = new float[n];
		for (int i = 0; i < n; i++)
		{
			array[i] = (float)(0.5 * (1.0 - Math.Cos(Math.PI * 2.0 * (double)i / (double)(n - 1))));
		}
		return array;
	}

	public static void FftInPlace(double[] real, double[] imag)
	{
		int num = real.Length;
		int num2 = 0;
		for (int i = 1; i < num; i++)
		{
			int num3 = num >> 1;
			while ((num2 & num3) != 0)
			{
				num2 ^= num3;
				num3 >>= 1;
			}
			num2 ^= num3;
			if (i < num2)
			{
				ref double reference = ref real[i];
				ref double reference2 = ref real[num2];
				double num4 = real[num2];
				double num5 = real[i];
				reference = num4;
				reference2 = num5;
				reference = ref imag[i];
				ref double reference3 = ref imag[num2];
				num5 = imag[num2];
				num4 = imag[i];
				reference = num5;
				reference3 = num4;
			}
		}
		for (int num6 = 2; num6 <= num; num6 <<= 1)
		{
			double num7 = Math.PI * -2.0 / (double)num6;
			double num8 = Math.Cos(num7);
			double num9 = Math.Sin(num7);
			int num10 = num6 >> 1;
			for (int j = 0; j < num; j += num6)
			{
				double num11 = 1.0;
				double num12 = 0.0;
				for (int k = 0; k < num10; k++)
				{
					int num13 = j + k;
					int num14 = num13 + num10;
					double num15 = real[num14] * num11 - imag[num14] * num12;
					double num16 = real[num14] * num12 + imag[num14] * num11;
					real[num14] = real[num13] - num15;
					imag[num14] = imag[num13] - num16;
					real[num13] += num15;
					imag[num13] += num16;
					double num17 = num11 * num8 - num12 * num9;
					num12 = num11 * num9 + num12 * num8;
					num11 = num17;
				}
			}
		}
	}
}
