using System;

namespace MaxTool.Core.Services;

public static class StartupRegistrationProof
{
	public static StartupProof Apply(bool enable, bool requireTask, Action write, Func<StartupReadback> read)
	{
		string text = "";
		try
		{
			write();
		}
		catch (Exception ex)
		{
			text = ex.Message;
		}
		StartupReadback startupReadback;
		try
		{
			startupReadback = read();
		}
		catch (Exception ex2)
		{
			startupReadback = new StartupReadback(null, null, OtherEntry: false);
			text = ex2.Message;
		}
		bool? flag;
		if ((!startupReadback.RunEntry).GetValueOrDefault(true) && !startupReadback.TaskEntry.GetValueOrDefault())
		{
			if ((!startupReadback.RunEntry).GetValueOrDefault())
			{
				bool? taskEntry = startupReadback.TaskEntry;
				if (taskEntry.HasValue && !taskEntry.GetValueOrDefault() && !startupReadback.OtherEntry)
				{
					flag = false;
					goto IL_0101;
				}
			}
			flag = null;
		}
		else
		{
			flag = true;
		}
		goto IL_0101;
		IL_0101:
		bool? flag2 = flag;
		bool flag3 = !startupReadback.OtherEntry && startupReadback.RunEntry.HasValue && startupReadback.TaskEntry.HasValue && ((!enable) ? (flag2 == false) : (requireTask ? (startupReadback.TaskEntry.GetValueOrDefault() && startupReadback.RunEntry == false) : (startupReadback.RunEntry.GetValueOrDefault() && startupReadback.TaskEntry == false)));
		string text2 = (startupReadback.TaskEntry.GetValueOrDefault() ? "task" : (startupReadback.RunEntry.GetValueOrDefault() ? "run" : ((!flag2).GetValueOrDefault() ? "none" : "unknown")));
		string message = ((!flag3) ? ("偏好已保存，但 Windows 自启动登记未通过核验；可重试。" + ((enable && requireTask && text2 == "run") ? "目前只有普通权限启动项。" : "") + ((text.Length == 0) ? "" : (" " + text))) : (enable ? "登录自启动已登记并读回。" : "已读回：登录自启动已关闭。"));
		return new StartupProof(enable, flag2, flag3, text2, message);
	}
}
