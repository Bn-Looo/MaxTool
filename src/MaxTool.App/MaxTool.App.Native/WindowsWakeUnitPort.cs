using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Security.Principal;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class WindowsWakeUnitPort : IWakeUnitPort
{
	private sealed record Pnp(string Id, string Label, string Class);

	private sealed record Binding(WakeUnit Unit, string RelativePath);

	private static bool Eq(string a, string b)
	{
		return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
	}

	private static string Str(ManagementBaseObject o, string key)
	{
		return (o[key] as string) ?? "";
	}

	private static List<Binding> Bindings()
	{
		EnumerationOptions options = new EnumerationOptions
		{
			ReturnImmediately = true,
			Rewindable = false,
			Timeout = TimeSpan.FromSeconds(4.0)
		};
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher(new ManagementScope("root\\CIMV2"), new ObjectQuery("SELECT PNPDeviceID,Name,PNPClass,Present,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE Present=TRUE"), options);
		using ManagementObjectCollection managementObjectCollection = managementObjectSearcher.Get();
		List<Pnp> list = new List<Pnp>();
		foreach (ManagementObject item in managementObjectCollection)
		{
			using (item)
			{
				object obj = item["Present"];
				if (obj is bool && (bool)obj)
				{
					list.Add(new Pnp(Str(item, "PNPDeviceID"), Str(item, "Name"), (Convert.ToUInt32(item["ConfigManagerErrorCode"] ?? ((object)uint.MaxValue)) == 0) ? Str(item, "PNPClass") : ""));
				}
			}
		}
		using ManagementObjectSearcher managementObjectSearcher2 = new ManagementObjectSearcher(new ManagementScope("root\\WMI"), new ObjectQuery("SELECT InstanceName,Active,Enable FROM MSPower_DeviceWakeEnable"), options);
		using ManagementObjectCollection managementObjectCollection2 = managementObjectSearcher2.Get();
		List<Binding> candidates = new List<Binding>();
		foreach (ManagementObject item2 in managementObjectCollection2)
		{
			using (item2)
			{
				string instance = Str(item2, "InstanceName");
				if (instance.Length == 0)
				{
					continue;
				}
				object obj2 = item2["Active"];
				if (!(obj2 is bool) || !(bool)obj2 || !(item2["Enable"] is bool enabled))
				{
					continue;
				}
				Pnp[] array = list.Where((Pnp p) => p.Id.Length > 0 && (Eq(instance, p.Id) || Eq(instance, p.Id + "_0"))).ToArray();
				if (array.Length == 1)
				{
					Pnp unit = array[0];
					string @class = unit.Class;
					if ((@class == "Mouse" || @class == "Net") && !string.IsNullOrWhiteSpace(unit.Label) && list.Count((Pnp x) => Eq(x.Label, unit.Label)) == 1)
					{
						candidates.Add(new Binding(new WakeUnit(instance, unit.Id, unit.Label, enabled), item2.Path.RelativePath));
					}
				}
			}
		}
		return candidates.Where(delegate(Binding c)
		{
			Binding c2 = c;
			return candidates.Count((Binding x) => Eq(x.Unit.DeviceId, c2.Unit.DeviceId)) == 1;
		}).ToList();
	}

	public IReadOnlyList<WakeUnit> Read()
	{
		return (from x in Bindings()
			select x.Unit).ToList();
	}

	public bool TryWrite(WakeUnit expected, bool enabled)
	{
		WakeUnit expected2 = expected;
		using WindowsIdentity ntIdentity = WindowsIdentity.GetCurrent();
		if (!new WindowsPrincipal(ntIdentity).IsInRole(WindowsBuiltInRole.Administrator))
		{
			return false;
		}
		Binding? binding = Bindings().SingleOrDefault((Binding x) => x.Unit == expected2);
		if (binding == null || expected2.Enabled == enabled)
		{
			return false;
		}
		using ManagementObject managementObject = new ManagementObject(new ManagementScope("root\\WMI"), new ManagementPath(binding.RelativePath), new ObjectGetOptions
		{
			Timeout = TimeSpan.FromSeconds(4.0)
		});
		managementObject.Get();
		if (Eq(Str(managementObject, "InstanceName"), expected2.Id))
		{
			object obj = managementObject["Active"];
			if (obj is bool && (bool)obj && managementObject["Enable"] is bool flag && flag == expected2.Enabled)
			{
				managementObject["Enable"] = enabled;
				managementObject.Put(new PutOptions
				{
					Type = PutType.UpdateOnly,
					Timeout = TimeSpan.FromSeconds(4.0)
				});
				return true;
			}
		}
		return false;
	}
}
