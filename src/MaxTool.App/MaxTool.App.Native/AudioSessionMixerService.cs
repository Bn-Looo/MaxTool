using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MaxTool.App.Native;

public static class AudioSessionMixerService
{
	private readonly record struct SessionProbe(IAudioSessionControlCore Control, ISessionVolumeControl Volume, int ProcessId, bool SystemSounds, bool Active, int VolumePercent, bool Muted, string Title, string Instance, string Endpoint);

	[ComImport]
	[Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
	private class MMDeviceEnumeratorCoClass
	{
	}

	[Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioEndpointReader
	{
		int UnusedSlot();

		[PreserveSig]
		int SelectDefaultRenderEndpoint(int flow, int role, out IAudioEndpointDevice endpoint);
	}

	[Guid("D666063F-1587-4E43-81F1-B948E807363F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioEndpointDevice
	{
		[PreserveSig]
		int OpenInterface(ref Guid iid, int contextFlags, nint activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);

		[PreserveSig]
		int OpenPropertyStore(int mode, out nint properties);

		[PreserveSig]
		int ReadEndpointId([MarshalAs(UnmanagedType.LPWStr)] out string id);
	}

	[Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISessionManager2
	{
		[PreserveSig]
		int GetControl(nint sessionGuid, uint streamFlags, out nint control);

		[PreserveSig]
		int GetVolume(nint sessionGuid, uint streamFlags, out nint volume);

		[PreserveSig]
		int CreateSessionCollection(out ISessionCollection sessions);
	}

	[Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISessionCollection
	{
		[PreserveSig]
		int CountSessions(out int count);

		[PreserveSig]
		int OpenSession(int index, out IAudioSessionControlCore session);
	}

	[Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioSessionControlCore
	{
		[PreserveSig]
		int ReadState(out int state);

		[PreserveSig]
		int ReadDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

		[PreserveSig]
		int AssignDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);

		[PreserveSig]
		int ReadIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);

		[PreserveSig]
		int AssignIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

		[PreserveSig]
		int ReadGrouping(out Guid grouping);

		[PreserveSig]
		int AssignGrouping(ref Guid grouping, ref Guid eventContext);

		[PreserveSig]
		int SubscribeNotifications(nint callback);

		[PreserveSig]
		int UnsubscribeNotifications(nint callback);
	}

	[Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioSessionControlExtended
	{
		[PreserveSig]
		int ReadState(out int state);

		[PreserveSig]
		int ReadDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

		[PreserveSig]
		int AssignDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid eventContext);

		[PreserveSig]
		int ReadIconPath([MarshalAs(UnmanagedType.LPWStr)] out string iconPath);

		[PreserveSig]
		int AssignIconPath([MarshalAs(UnmanagedType.LPWStr)] string iconPath, ref Guid eventContext);

		[PreserveSig]
		int ReadGrouping(out Guid grouping);

		[PreserveSig]
		int AssignGrouping(ref Guid grouping, ref Guid eventContext);

		[PreserveSig]
		int SubscribeNotifications(nint callback);

		[PreserveSig]
		int UnsubscribeNotifications(nint callback);

		[PreserveSig]
		int ReadSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string identifier);

		[PreserveSig]
		int ReadSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string identifier);

		[PreserveSig]
		int ReadOwnerProcessId(out uint processId);

		[PreserveSig]
		int IsSystemSoundsTrack();

		[PreserveSig]
		int ConfigureDucking([MarshalAs(UnmanagedType.Bool)] bool optOut);
	}

	[Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface ISessionVolumeControl
	{
		[PreserveSig]
		int SetLevel(float level, ref Guid eventContext);

		[PreserveSig]
		int ReadLevel(out float level);

		[PreserveSig]
		int SetMuted([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid eventContext);

		[PreserveSig]
		int ReadMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
	}

	private const int StateInactive = 0;

	private const int StateActive = 1;

	private const int StateExpired = 2;

	private const int FlowRender = 0;

	private const int RoleMultimedia = 1;

	private const int ContextAll = 23;

	private static readonly object EndpointLock = new object();

	private static Dictionary<string, HashSet<string>> _targetInstances = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

	private static string _listedEndpoint = string.Empty;

	private static readonly Dictionary<string, string> FriendlyAppNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		["chrome"] = "Google Chrome",
		["msedge"] = "Microsoft Edge",
		["firefox"] = "Firefox",
		["discord"] = "Discord",
		["kook"] = "KOOK 语音",
		["yy"] = "YY 语音",
		["qq"] = "QQ",
		["wechat"] = "微信",
		["weixin"] = "微信",
		["cloudmusic"] = "网易云音乐",
		["qqmusic"] = "QQ 音乐",
		["spotify"] = "Spotify",
		["steam"] = "Steam",
		["steamwebhelper"] = "Steam",
		["potplayermini64"] = "PotPlayer",
		["mpv"] = "mpv",
		["vlc"] = "VLC"
	};

	private static string Key(string value)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
	}

	internal static string AppIdentity(string? executable, bool systemSounds)
	{
		if (systemSounds)
		{
			return "system";
		}
		if (string.IsNullOrEmpty(executable) || !Path.IsPathFullyQualified(executable))
		{
			return string.Empty;
		}
		try
		{
			return Key(Path.GetFullPath(executable).ToUpperInvariant());
		}
		catch (ArgumentException)
		{
			return string.Empty;
		}
	}

	private static string SessionAppIdentity(SessionProbe probe)
	{
		if (probe.SystemSounds)
		{
			return AppIdentity(null, systemSounds: true);
		}
		if (probe.ProcessId <= 0 || probe.ProcessId == Environment.ProcessId)
		{
			return string.Empty;
		}
		try
		{
			using Process process = Process.GetProcessById(probe.ProcessId);
			return AppIdentity(process.HasExited ? null : process.MainModule?.FileName, systemSounds: false);
		}
		catch
		{
			return string.Empty;
		}
	}

	public static List<AudioSessionItem> GetAudioSessions(int highlightPid = 0)
	{
		lock (EndpointLock)
		{
			Dictionary<string, AudioSessionItem> sessions = new Dictionary<string, AudioSessionItem>(StringComparer.Ordinal);
			Dictionary<string, HashSet<string>> targets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
			string listedEndpoint = string.Empty;
			EnumerateSessions(delegate(SessionProbe probe)
			{
				if (probe.SystemSounds || (probe.ProcessId > 0 && probe.ProcessId != Environment.ProcessId))
				{
					string text = SessionAppIdentity(probe);
					string text2 = ((text.Length != 0) ? text : $"unavailable:{probe.ProcessId}");
					listedEndpoint = probe.Endpoint;
					if (text.Length != 0 && probe.Instance.Length != 0 && listedEndpoint.Length != 0)
					{
						if (!targets.TryGetValue(text, out HashSet<string>? value2))
						{
							HashSet<string> hashSet2 = (targets[text] = new HashSet<string>(StringComparer.Ordinal));
							value2 = hashSet2;
						}
						value2.Add(probe.Instance);
					}
					if (sessions.TryGetValue(text2, out AudioSessionItem? value3))
					{
						value3.IsActive |= probe.Active;
						value3.VolumePercent = Math.Max(value3.VolumePercent, probe.VolumePercent);
						value3.IsMuted &= probe.Muted;
						value3.IsGame |= highlightPid > 4 && probe.ProcessId == highlightPid;
					}
					else
					{
						(string, string) tuple = BuildProcessIdentity(probe.ProcessId, probe.SystemSounds, probe.Title);
						sessions[text2] = new AudioSessionItem
						{
							Pid = probe.ProcessId,
							AppId = text2,
							ProcessName = tuple.Item1,
							DisplayName = tuple.Item2,
							VolumePercent = probe.VolumePercent,
							IsMuted = probe.Muted,
							IsActive = probe.Active,
							IsSystemSounds = probe.SystemSounds,
							IsGame = (highlightPid > 4 && probe.ProcessId == highlightPid),
							Controllable = (text.Length != 0 && probe.Instance.Length != 0 && listedEndpoint.Length != 0)
						};
					}
				}
			});
			foreach (AudioSessionItem value4 in sessions.Values)
			{
				value4.Controllable = targets.TryGetValue(value4.AppId, out HashSet<string>? value);
				value4.Selection = ((value == null) ? string.Empty : ListSelection(listedEndpoint, value));
			}
			_targetInstances = targets;
			_listedEndpoint = listedEndpoint;
			return (from item in sessions.Values
				orderby item.IsSystemSounds descending, item.IsGame descending, item.IsActive descending
				select item).ThenBy<AudioSessionItem, string>((AudioSessionItem item) => item.DisplayName, StringComparer.OrdinalIgnoreCase).ThenBy<AudioSessionItem, string>((AudioSessionItem item) => item.AppId, StringComparer.Ordinal).ToList();
		}
	}

	private static string ListSelection(string endpoint, HashSet<string> instances)
	{
		return Key(endpoint + "\u001f" + string.Join("\u001f", instances.Order<string>(StringComparer.Ordinal)));
	}

	public static bool SetAppVolume(string identity, string selection, int volumePercent)
	{
		Guid context = Guid.Empty;
		float level = (float)Math.Clamp(volumePercent, 0, 100) / 100f;
		float level2;
		return UpdateListedApp(identity, selection, (SessionProbe probe) => probe.Volume.SetLevel(level, ref context) == 0 && probe.Volume.ReadLevel(out level2) == 0 && float.IsFinite(level2) && Math.Abs(level2 - level) <= 0.006f);
	}

	public static bool SetAppMuted(string identity, string selection, bool muted)
	{
		Guid context = Guid.Empty;
		bool muted2;
		return UpdateListedApp(identity, selection, (SessionProbe probe) => probe.Volume.SetMuted(muted, ref context) == 0 && probe.Volume.ReadMute(out muted2) == 0 && muted2 == muted);
	}

	private static bool UpdateListedApp(string identity, string selection, Func<SessionProbe, bool> writeRead)
	{
		string identity2 = identity;
		Func<SessionProbe, bool> writeRead2 = writeRead;
		lock (EndpointLock)
		{
			if (_listedEndpoint.Length == 0 || !_targetInstances.TryGetValue(identity2, out HashSet<string>? listed) || selection != ListSelection(_listedEndpoint, listed))
			{
				return false;
			}
			int matched = 0;
			int verified = 0;
			EnumerateSessions(delegate(SessionProbe probe)
			{
				if (!(probe.Endpoint != _listedEndpoint) && listed.Contains(probe.Instance) && !(SessionAppIdentity(probe) != identity2))
				{
					matched++;
					if (writeRead2(probe))
					{
						verified++;
					}
				}
			});
			return matched > 0 && matched == listed.Count && matched == verified;
		}
	}

	public static bool SetProcessMuted(int pid, bool muted)
	{
		bool previousMuted;
		return TrySetProcessMuted(pid, muted, out previousMuted);
	}

	public static bool TrySetProcessMuted(int pid, bool muted, out bool previousMuted)
	{
		bool anyChanged = false;
		bool allMutedBefore = true;
		Guid eventContext = Guid.Empty;
		EnumerateSessions(delegate(SessionProbe probe)
		{
			if (probe.ProcessId == pid)
			{
				if (probe.Volume.ReadMute(out var muted2) == 0)
				{
					allMutedBefore &= muted2;
				}
				if (probe.Volume.SetMuted(muted, ref eventContext) == 0)
				{
					anyChanged = true;
				}
			}
		});
		previousMuted = anyChanged && allMutedBefore;
		return anyChanged;
	}

	private static void EnumerateSessions(Action<SessionProbe> visitor)
	{
		Action<SessionProbe> visitor2 = visitor;
		RunWithEnumerator(delegate(ISessionCollection enumerator, string endpoint)
		{
			if (enumerator.CountSessions(out var count) == 0 && count > 0)
			{
				for (int i = 0; i < count; i++)
				{
					IAudioSessionControlCore? session = null;
					try
					{
						if (enumerator.OpenSession(i, out session) == 0 && session != null && session.ReadState(out var state) == 0 && state != 2)
						{
							IAudioSessionControlExtended? audioSessionControlExtended = session as IAudioSessionControlExtended;
							ISessionVolumeControl? sessionVolumeControl = session as ISessionVolumeControl;
							if (audioSessionControlExtended != null && sessionVolumeControl != null)
							{
								bool flag = audioSessionControlExtended.IsSystemSoundsTrack() == 0;
								uint processId;
								int num = audioSessionControlExtended.ReadOwnerProcessId(out processId);
								int processId2 = ((!flag) ? ((num == 0) ? ((int)processId) : (-1)) : 0);
								string identifier;
								string instance = ((audioSessionControlExtended.ReadSessionInstanceIdentifier(out identifier) == 0) ? (identifier ?? string.Empty) : string.Empty);
								float level = 1f;
								bool muted = false;
								sessionVolumeControl.ReadLevel(out level);
								sessionVolumeControl.ReadMute(out muted);
								int volumePercent = Math.Clamp((int)Math.Round(level * 100f), 0, 100);
								string name = string.Empty;
								try
								{
									session.ReadDisplayName(out name);
								}
								catch
								{
								}
								visitor2(new SessionProbe(session, sessionVolumeControl, processId2, flag, state == 1, volumePercent, muted, name, instance, endpoint));
							}
						}
					}
					catch
					{
					}
					finally
					{
						DropComObject(session);
					}
				}
			}
		});
	}

	private static void RunWithEnumerator(Action<ISessionCollection, string> handler)
	{
		lock (EndpointLock)
		{
			IAudioEndpointReader? audioEndpointReader = null;
			IAudioEndpointDevice? endpoint = null;
			ISessionManager2? sessionManager = null;
			ISessionCollection? sessions = null;
			try
			{
				audioEndpointReader = (IAudioEndpointReader)new MMDeviceEnumeratorCoClass();
				if (audioEndpointReader.SelectDefaultRenderEndpoint(0, 1, out endpoint) != 0 || endpoint == null)
				{
					return;
				}
				Guid iid = typeof(ISessionManager2).GUID;
				if (endpoint.OpenInterface(ref iid, 23, 0, out object instance) == 0 && instance != null)
				{
					sessionManager = (ISessionManager2)instance;
					if (sessionManager.CreateSessionCollection(out sessions) == 0 && sessions != null)
					{
						string id;
						string arg = ((endpoint.ReadEndpointId(out id) == 0 && !string.IsNullOrEmpty(id)) ? Key(id) : string.Empty);
						handler(sessions, arg);
					}
				}
			}
			catch
			{
			}
			finally
			{
				DropComObject(sessions);
				DropComObject(sessionManager);
				DropComObject(endpoint);
				DropComObject(audioEndpointReader);
			}
		}
	}

	private static void DropComObject(object? instance)
	{
		if (instance != null && Marshal.IsComObject(instance))
		{
			Marshal.ReleaseComObject(instance);
		}
	}

	private static (string ProcessName, string DisplayName) BuildProcessIdentity(int pid, bool systemSounds, string? sessionTitle)
	{
		if (systemSounds)
		{
			return (ProcessName: "System", DisplayName: "系统提示音");
		}
		string text = $"PID {pid}";
		string text2 = string.Empty;
		try
		{
			using Process process = Process.GetProcessById(pid);
			text = process.ProcessName;
			text2 = ((!FriendlyAppNames.TryGetValue(text, out string? value)) ? (ReadWindowTitle(process) ?? string.Empty) : value);
		}
		catch
		{
		}
		if (string.IsNullOrWhiteSpace(text2) && !string.IsNullOrWhiteSpace(sessionTitle) && sessionTitle[0] != '@')
		{
			text2 = sessionTitle.Trim();
		}
		if (string.IsNullOrWhiteSpace(text2))
		{
			text2 = text;
		}
		if (text2.Length > 34)
		{
			text2 = text2.Substring(0, 34).TrimEnd() + "…";
		}
		return (ProcessName: text, DisplayName: text2);
	}

	private static string? ReadWindowTitle(Process process)
	{
		try
		{
			string mainWindowTitle = process.MainWindowTitle;
			return string.IsNullOrWhiteSpace(mainWindowTitle) ? null : mainWindowTitle.Trim();
		}
		catch
		{
			return null;
		}
	}
}
