using System;

namespace MaxTool.Core.Services;

public sealed record FanSettingReceipt(bool Ok, bool Saved, bool HardwareApplied, string Message)
{
	public static FanSettingReceipt Fail(string message)
	{
		return new FanSettingReceipt(Ok: false, Saved: false, HardwareApplied: false, message);
	}

	public static FanSettingReceipt Apply(string kind, string text, int value, Func<(bool Ok, string State, string Text, int Value, string Error)> send, Action save)
	{
		string text2 = ((kind == "external") ? "register-readback" : "service-policy");
		try
		{
			(bool, string, string, int, string) tuple = send();
			if (!tuple.Item1 || tuple.Item2 != text2 || tuple.Item3 != text || tuple.Item4 != value)
			{
				return Fail(string.IsNullOrWhiteSpace(tuple.Item5) ? "回执不完整或已过期，未保存新的风扇设置" : tuple.Item5);
			}
			save();
			return new FanSettingReceipt(Ok: true, Saved: true, kind == "external", (kind == "external") ? "外置风扇控制寄存器已读回" : (value == 0 ? "曲线双向平滑已关闭（即时响应），已保存到硬件服务策略" : $"双向平滑 {value} 秒（升速渐进、降速柔和）已保存到硬件服务策略"));
		}
		catch (Exception ex)
		{
			return Fail("操作未确认：" + ex.Message);
		}
	}
}
