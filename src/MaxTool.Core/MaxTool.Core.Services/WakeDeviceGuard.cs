using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MaxTool.Core.Services;

public sealed class WakeDeviceGuard
{
	[CompilerGenerated]
	private IWakeUnitPort _003Cdevices_003EP;

	[CompilerGenerated]
	private IWakeBookStore _003Cstore_003EP;

	[CompilerGenerated]
	private Func<DateTimeOffset>? _003Cclock_003EP;

	private static readonly object gate = new object();

	private static long masterRevision;

	private readonly Dictionary<string, (WakeUnit Device, DateTimeOffset When, long Revision, long BookGeneration)> choices;

	public WakeDeviceGuard(IWakeUnitPort devices, IWakeBookStore store, Func<DateTimeOffset>? clock = null)
	{
		_003Cdevices_003EP = devices;
		_003Cstore_003EP = store;
		_003Cclock_003EP = clock;
		choices = new Dictionary<string, (WakeUnit, DateTimeOffset, long, long)>();
	}

	private DateTimeOffset Now()
	{
		return _003Cclock_003EP?.Invoke() ?? DateTimeOffset.UtcNow;
	}

	private static List<WakeUnit> Eligible(IReadOnlyList<WakeUnit> items)
	{
		IReadOnlyList<WakeUnit> items2 = items;
		return items2.Where(delegate(WakeUnit i)
		{
			WakeUnit j = i;
			return !string.IsNullOrWhiteSpace(j.Id) && !string.IsNullOrWhiteSpace(j.Label) && !string.IsNullOrWhiteSpace(j.DeviceId) && items2.Count((WakeUnit x) => Eq(x.Id, j.Id)) == 1 && items2.Count((WakeUnit x) => Eq(x.Label, j.Label)) == 1 && items2.Count((WakeUnit x) => Eq(x.DeviceId, j.DeviceId)) == 1;
		}).ToList();
	}

	private static bool Eq(string x, string y)
	{
		return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
	}

	private static bool Same(WakeUnit d, WakeEntry e)
	{
		if (Eq(d.Id, e.Id) && Eq(d.DeviceId, e.DeviceId))
		{
			return Eq(d.Label, e.Label);
		}
		return false;
	}

	private static bool Same(WakeUnit d, WakeUnit e)
	{
		if (Eq(d.Id, e.Id) && Eq(d.DeviceId, e.DeviceId))
		{
			return Eq(d.Label, e.Label);
		}
		return false;
	}

	private static WakeReceipt Fail(string message)
	{
		return new WakeReceipt(Ok: false, Verified: false, message);
	}

	private void Log(WakeBook b, string label, string status)
	{
		b.History.Add(new WakeLog(Now(), label, status));
		if (b.History.Count > 128)
		{
			b.History.RemoveRange(0, b.History.Count - 128);
		}
	}

	public WakeView List()
	{
		lock (gate)
		{
			choices.Clear();
			WakeBook? wakeBook = null;
			try
			{
				using (_003Cstore_003EP.Lease())
				{
					wakeBook = _003Cstore_003EP.Load();
					List<WakeUnit> list = Eligible(_003Cdevices_003EP.Read());
					List<WakeRow> list2 = new List<WakeRow>();
					foreach (WakeUnit d in list)
					{
						bool flag = wakeBook.Active.Any((WakeEntry e) => Same(d, e));
						if (d.Enabled || flag)
						{
							string text = Guid.NewGuid().ToString("N");
							choices[text] = (d, Now(), masterRevision, wakeBook.Generation);
							list2.Add(new WakeRow(text, d.Label, d.Enabled, flag, d.DeviceId));
						}
					}
					string message = ((list2.Count == 0) ? "没有可单独确认的可用设备" : "只列出身份唯一的可唤醒设备和有还原记录的设备");
					List<WakeEntry> active = wakeBook.Active;
					int count = active.Count;
					List<WakeEntry> list3 = new List<WakeEntry>(count);
					CollectionsMarshal.SetCount(list3, count);
					Span<WakeEntry> span = CollectionsMarshal.AsSpan(list3);
					int num = 0;
					Span<WakeEntry> span2 = CollectionsMarshal.AsSpan(active);
					span2.CopyTo(span.Slice(num, span2.Length));
					num += span2.Length;
					List<WakeLog> list4 = new List<WakeLog>();
					list4.AddRange(wakeBook.History.TakeLast(8).Reverse());
					return new WakeView(Ok: true, message, list2, list3, list4);
				}
			}
			catch
			{
				return new WakeView(Ok: false, "未能读取设备或还原记录；未修改系统。", new List<WakeRow>(), wakeBook?.Active ?? new List<WakeEntry>(), wakeBook?.History.TakeLast(8).Reverse().ToList() ?? new List<WakeLog>());
			}
		}
	}

	public WakeReceipt Disable(string token, bool confirmed)
	{
		lock (gate)
		{
			try
			{
				if (!confirmed || !choices.Remove(token, out var choice) || choice.Revision != masterRevision || Now() - choice.When > TimeSpan.FromMinutes(2.0) || Now() < choice.When)
				{
					return Fail("选择已过期，请重新读取并确认设备。");
				}
				using (_003Cstore_003EP.Lease())
				{
					WakeBook wakeBook = _003Cstore_003EP.Load();
					if (choice.BookGeneration != wakeBook.Generation)
					{
						return Fail("选择已过期，请重新读取并确认设备。");
					}
					WakeUnit? d = Eligible(_003Cdevices_003EP.Read()).SingleOrDefault((WakeUnit x) => Same(x, choice.Device));
					if ((object?)d == null || !d.Enabled || wakeBook.Active.Any((WakeEntry wakeEntry) => Eq(wakeEntry.Id, d.Id)))
					{
						return Fail("设备已变化、已关闭或等待还原；未写入。");
					}
					if (wakeBook.Active.Count >= 128)
					{
						return Fail("还原记录已满，请先还原已有设备。");
					}
					WakeEntry e = new WakeEntry(d.Id, d.DeviceId, d.Label, d.Enabled, Target: false, Now());
					wakeBook.Active.Add(e);
					Log(wakeBook, d.Label, "已保存原值，准备关闭");
					_003Cstore_003EP.Save(wakeBook);
					bool flag = false;
					try
					{
						flag = _003Cdevices_003EP.TryWrite(d, enabled: false);
					}
					catch
					{
					}
					WakeUnit? wakeUnit = Eligible(_003Cdevices_003EP.Read()).SingleOrDefault((WakeUnit x) => Same(x, e));
					if (flag && (object?)wakeUnit != null && !wakeUnit.Enabled)
					{
						wakeBook.Active[wakeBook.Active.IndexOf(e)] = e with
						{
							Stage = "verified"
						};
						Log(wakeBook, d.Label, "关闭已读回");
						_003Cstore_003EP.Save(wakeBook);
						return new WakeReceipt(Ok: true, Verified: true, "该设备的唤醒许可已关闭并读回。");
					}
					if ((object?)wakeUnit != null && wakeUnit.Enabled)
					{
						wakeBook.Active.Remove(e);
					}
					Log(wakeBook, d.Label, "关闭未确认");
					_003Cstore_003EP.Save(wakeBook);
					return Fail("关闭未确认；未读回原值时保留还原记录。");
				}
			}
			catch
			{
				return Fail("设备或记录不可用；未确认更改。若已写入，请在还原记录中重试。");
			}
		}
	}

	public WakeReceipt Restore(string? id, bool confirmed, bool acknowledgeUnverified = false)
	{
		string? id2 = id;
		lock (gate)
		{
			try
			{
				if (!confirmed)
				{
					return Fail("请先确认还原。");
				}
				choices.Clear();
				if (id2 == null)
				{
					masterRevision++;
				}
				using (_003Cstore_003EP.Lease())
				{
					WakeBook wakeBook = _003Cstore_003EP.Load();
					if (id2 == null)
					{
						wakeBook.Generation++;
						_003Cstore_003EP.Save(wakeBook);
					}
					WakeEntry[] array = wakeBook.Active.Where((WakeEntry wakeEntry) => id2 == null || Eq(wakeEntry.Id, id2)).ToArray();
					if (array.Length == 0)
					{
						return (id2 == null) ? new WakeReceipt(Ok: true, Verified: true, "没有需要还原的设备。") : Fail("未找到该设备的还原记录，未执行。");
					}
					bool flag = true;
					WakeEntry[] array2 = array;
					foreach (WakeEntry e in array2)
					{
						if (e.Stage != "verified" && (id2 == null || !acknowledgeUnverified))
						{
							flag = false;
							continue;
						}
						bool flag2 = false;
						try
						{
							WakeUnit? wakeUnit = Eligible(_003Cdevices_003EP.Read()).SingleOrDefault((WakeUnit x) => Same(x, e));
							if (wakeUnit != null)
							{
								if (wakeUnit.Enabled == e.Original)
								{
									flag2 = true;
								}
								else if (wakeUnit.Enabled == e.Target)
								{
									bool num = _003Cdevices_003EP.TryWrite(wakeUnit, e.Original);
									WakeUnit? wakeUnit2 = Eligible(_003Cdevices_003EP.Read()).SingleOrDefault((WakeUnit x) => Same(x, e));
									flag2 = num && wakeUnit2 != null && wakeUnit2.Enabled == e.Original;
								}
							}
						}
						catch
						{
						}
						if (flag2)
						{
							wakeBook.Active.Remove(e);
						}
						else
						{
							flag = false;
						}
						Log(wakeBook, e.Label, flag2 ? "原值已读回，还原完成" : "还原未确认，保留原值");
						_003Cstore_003EP.Save(wakeBook);
					}
					return flag ? new WakeReceipt(Ok: true, Verified: true, "原唤醒许可已还原并核验。") : (wakeBook.Active.Any((WakeEntry wakeEntry) => wakeEntry.Stage != "verified") ? Fail("存在未核验的旧设置，未自动写入。请按设备检查再决定是否还原。") : Fail("部分设备离线、权限不足或读回不符；仍保留还原记录。"));
				}
			}
			catch
			{
				return Fail("还原记录不可用或保存失败；未确认还原。");
			}
		}
	}
}
