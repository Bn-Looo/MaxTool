using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace MaxTool.App.Native;

internal static class SystemIncidentReport
{
	private static readonly (string Channel, string Condition)[] Channels = new(string, string)[3]
	{
		("System", "Provider[@Name='Microsoft-Windows-WHEA-Logger'] or Provider[@Name='nvlddmkm'] or Provider[@Name='Display'] or Provider[@Name='Microsoft-Windows-Kernel-PnP'] or Provider[@Name='Microsoft-Windows-WER-SystemErrorReporting'] or Provider[@Name='Microsoft-Windows-Kernel-Power'] or Provider[@Name='EventLog'] or Provider[@Name='Microsoft-Windows-Kernel-General']"),
		("Application", "Provider[@Name='Windows Error Reporting'] and EventID=1001"),
		("Microsoft-Windows-Kernel-PnP/Configuration", "EventID=400 or EventID=410 or EventID=411 or EventID=420 or EventID=442")
	};

	internal static string? Describe(string source, int id, string xml)
	{
		string? text;
		switch (source)
		{
		case "Microsoft-Windows-Kernel-Power":
			if (id == 41)
			{
				text = "异常重启（不等于供电故障）";
				break;
			}
			goto default;
		case "EventLog":
			if (id == 6008)
			{
				text = "上次意外关机";
				break;
			}
			goto default;
		case "Microsoft-Windows-Kernel-General":
			if (id == 12)
			{
				text = "系统启动";
				break;
			}
			goto default;
		case "Microsoft-Windows-WER-SystemErrorReporting":
			if (id == 1001)
			{
				text = "系统错误检查";
				break;
			}
			goto default;
		case "Display":
			if (id == 4101)
			{
				text = "显示驱动超时后恢复";
				break;
			}
			goto default;
		case "Windows Error Reporting":
			if (id == 1001)
			{
				text = "内核故障报告";
				break;
			}
			goto default;
		case "Microsoft-Windows-Kernel-PnP":
			if (id <= 400)
			{
				if (id != 219 && id != 400)
				{
					goto default;
				}
			}
			else if ((uint)(id - 410) > 1u && id != 420 && id != 442)
			{
				goto default;
			}
			text = "显卡设备事件";
			break;
		case "Microsoft-Windows-WHEA-Logger":
			text = "硬件错误记录";
			break;
		case "nvlddmkm":
			text = "NVIDIA 驱动事件";
			break;
		default:
			text = null;
			break;
		}
		string? text2 = text;
		if (text2 == null)
		{
			return null;
		}
		XElement[] data = (from x in XElement.Parse(xml).Descendants()
			where x.Name.LocalName == "Data"
			select x).ToArray();
		if (source == "Windows Error Reporting")
		{
			text = Field("EventName");
			if (!(text == "LiveKernelEvent") && !(text == "BlueScreen"))
			{
				return null;
			}
			text2 = Field("EventName");
		}
		if (source == "Microsoft-Windows-Kernel-PnP")
		{
			if (!data.Any((XElement x) => x.Value.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase) || x.Value.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) || x.Value.Contains("4d36e968-e325-11ce-bfc1-08002be10318", StringComparison.OrdinalIgnoreCase)))
			{
				return null;
			}
			text2 = id switch
			{
				410 => "相关设备启动", 
				411 => "相关设备启动失败", 
				420 => "相关设备移除", 
				_ => "相关设备配置变动", 
			};
		}
		string? text3 = Field("BugcheckCode");
		if (text3 != null && uint.TryParse(text3, out var result) && result != 0)
		{
			text2 += $" 停止码=0x{result:X8}";
		}
		if (source == "Microsoft-Windows-WER-SystemErrorReporting")
		{
			string? text4 = Field("param1");
			string? text5 = ((text4 != null) ? text4.Split(' ')[0] : null);
			if (text5 != null && text5.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text5.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var result2))
			{
				text2 += $" 停止码=0x{result2:X8}";
			}
		}
		if (source == "Windows Error Reporting")
		{
			string? text6 = Field("P1");
			if (text6 != null)
			{
				int length = text6.Length;
				if (length > 0 && length <= 8 && text6.All(Uri.IsHexDigit))
				{
					text2 = text2 + " 代码=" + text6;
				}
			}
		}
		string[] array = new string[7] { "ErrorSource", "ErrorType", "Bus", "Device", "Function", "Problem", "Status" };
		foreach (string text7 in array)
		{
			string? text8 = Field(text7);
			if (text8 == null)
			{
				continue;
			}
			int length2 = text8.Length;
			if (length2 <= 0 || length2 > 10)
			{
				continue;
			}
			if (!uint.TryParse(text8, out var _))
			{
				if (!text8.StartsWith("0x"))
				{
					continue;
				}
				text = text8;
				if (!text.Substring(2, text.Length - 2).All(Uri.IsHexDigit))
				{
					continue;
				}
			}
			text2 = text2 + " " + text7 + "=" + text8;
		}
		return $"{source} #{id} {text2}";
		string? Field(string name)
		{
			string name2 = name;
			return data.FirstOrDefault((XElement x) => string.Equals((string?)x.Attribute("Name"), name2, StringComparison.OrdinalIgnoreCase))?.Value;
		}
	}

	public static string Collect()
	{
		List<(DateTime, string)> list = new List<(DateTime, string)>();
		StringBuilder stringBuilder = new StringBuilder("最近24小时系统事件（本地时间，按记录时间倒序；重启后的补记时间不等于死机时间）\n");
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(28, 1, stringBuilder2);
		handler.AppendLiteral("采集 ");
		handler.AppendFormatted(DateTimeOffset.Now, "yyyy-MM-dd HH:mm:ss zzz");
		handler.AppendLiteral("；设备变动不单独证明掉线；没有记录不代表没有故障。");
		stringBuilder3.AppendLine(ref handler);
		(string, string)[] channels = Channels;
		for (int i = 0; i < channels.Length; i++)
		{
			(string, string) tuple = channels[i];
			string item = tuple.Item1;
			string item2 = tuple.Item2;
			int num = 0;
			int num2 = 0;
			int num3 = 0;
			try
			{
				Stopwatch stopwatch = Stopwatch.StartNew();
				using EventLogReader eventLogReader = new EventLogReader(new EventLogQuery(item, PathType.LogName, "*[System[TimeCreated[timediff(@SystemTime) <= 86400000] and (" + item2 + ")]]")
				{
					ReverseDirection = true
				});
				while (num < 800 && num2 < 100 && stopwatch.ElapsedMilliseconds < 1800)
				{
					using EventRecord eventRecord = eventLogReader.ReadEvent(TimeSpan.FromMilliseconds(350.0));
					if (eventRecord == null)
					{
						break;
					}
					num++;
					try
					{
						DateTime? timeCreated = eventRecord.TimeCreated;
						if (!timeCreated.HasValue)
						{
							continue;
						}
						DateTime valueOrDefault = timeCreated.GetValueOrDefault();
						if (!(valueOrDefault < DateTime.Now.AddDays(-1.0)) && !(valueOrDefault > DateTime.Now))
						{
							string? text = Describe(eventRecord.ProviderName ?? "", eventRecord.Id, eventRecord.ToXml());
							if (text != null)
							{
								list.Add((valueOrDefault, $"{text} level={eventRecord.Level}"));
								num2++;
							}
						}
					}
					catch (Exception)
					{
						num3++;
					}
					continue;
				}
				bool flag = num >= 800 || num2 >= 100 || stopwatch.ElapsedMilliseconds >= 1800;
				stringBuilder.AppendLine($"{item}: 命中 {num2}，解析失败 {num3}" + (flag ? "（已截断）" : ""));
			}
			catch (Exception ex2)
			{
				stringBuilder2 = stringBuilder;
				StringBuilder stringBuilder4 = stringBuilder2;
				handler = new StringBuilder.AppendInterpolatedStringHandler(12, 3, stringBuilder2);
				handler.AppendFormatted(item);
				handler.AppendLiteral(": 未能完整读取 ");
				handler.AppendFormatted(ex2.GetType().Name);
				handler.AppendLiteral(" 0x");
				handler.AppendFormatted(ex2.HResult, "X8");
				stringBuilder4.AppendLine(ref handler);
			}
		}
		foreach (var item3 in list.OrderByDescending<(DateTime, string), DateTime>(((DateTime At, string Body) x) => x.At))
		{
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder5 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(1, 2, stringBuilder2);
			handler.AppendFormatted(item3.Item1, "yyyy-MM-dd HH:mm:ss.fff");
			handler.AppendLiteral(" ");
			handler.AppendFormatted(item3.Item2);
			stringBuilder5.AppendLine(ref handler);
		}
		return stringBuilder.ToString();
	}
}
