#define TRACE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MaxTool.App.Native;

internal sealed class ModernStandbyEpoch : IDisposable
{
	[UnmanagedFunctionPointer(CallingConvention.Winapi)]
	private delegate uint NativeCallback(nint context, uint type, nint setting);

	private struct Subscriber
	{
		internal nint Callback;

		internal nint Context;
	}

	private static readonly object RootsLock = new object();

	private static readonly HashSet<ModernStandbyEpoch> Roots = new HashSet<ModernStandbyEpoch>();

	private readonly object _gate = new object();

	private readonly EpochSetting _setting;

	private readonly Action<bool> _changed;

	private readonly NativeCallback _callback;

	private bool _live = true;

	private bool _inside;

	private nint _registration;

	internal static EpochSetting? VerifiedContract => null;

	[DllImport("powrprof.dll", ExactSpelling = true)]
	private static extern uint PowerSettingRegisterNotification(in Guid setting, uint flags, in Subscriber recipient, out nint registration);

	[DllImport("powrprof.dll", ExactSpelling = true)]
	private static extern uint PowerSettingUnregisterNotification(nint registration);

	internal ModernStandbyEpoch(EpochSetting setting, Action<bool> changed)
	{
		_setting = setting;
		_changed = changed;
		_callback = OnSetting;
	}

	internal static ModernStandbyEpoch? Subscribe(Action<bool> changed, out string status)
	{
		EpochSetting? verifiedContract = VerifiedContract;
		if ((object?)verifiedContract == null)
		{
			status = "signal-unverified";
			return null;
		}
		ModernStandbyEpoch modernStandbyEpoch = new ModernStandbyEpoch(verifiedContract, changed);
		lock (RootsLock)
		{
			Roots.Add(modernStandbyEpoch);
		}
		try
		{
			Subscriber subscriber = default(Subscriber);
			subscriber.Callback = Marshal.GetFunctionPointerForDelegate(modernStandbyEpoch._callback);
			Subscriber recipient = subscriber;
			Guid setting = verifiedContract.Id;
			if (PowerSettingRegisterNotification(in setting, 2u, in recipient, out modernStandbyEpoch._registration) == 0 && modernStandbyEpoch._registration != 0)
			{
				status = "listening";
				return modernStandbyEpoch;
			}
		}
		catch (Exception ex) when (((ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
		}
		modernStandbyEpoch.Dispose();
		status = "registration-failed";
		return null;
	}

	private uint OnSetting(nint context, uint type, nint data)
	{
		if (type != 32787 || data == 0)
		{
			return 0u;
		}
		try
		{
			Guid guid = Marshal.PtrToStructure<Guid>(data);
			if (guid != _setting.Id || Marshal.ReadInt32(data, 16) != 4)
			{
				return 0u;
			}
			Accept(guid, (uint)Marshal.ReadInt32(data, 20));
		}
		catch (Exception ex)
		{
			Trace.WriteLine(ex.GetType().Name);
		}
		return 0u;
	}

	internal void Accept(Guid id, uint value)
	{
		lock (_gate)
		{
			if (_live && !(id != _setting.Id) && (value == _setting.Enter || value == _setting.Exit))
			{
				bool flag = value == _setting.Enter;
				if (flag != _inside)
				{
					_inside = flag;
					_changed(flag);
				}
			}
		}
	}

	public void Dispose()
	{
		lock (_gate)
		{
			if (!_live)
			{
				return;
			}
			_live = false;
			if (_inside)
			{
				_inside = false;
				_changed(obj: false);
			}
		}
		if (_registration != 0 && PowerSettingUnregisterNotification(_registration) != 0)
		{
			return;
		}
		lock (RootsLock)
		{
			Roots.Remove(this);
		}
	}
}
