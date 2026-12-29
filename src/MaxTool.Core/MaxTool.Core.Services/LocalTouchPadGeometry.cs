using System;

namespace MaxTool.Core.Services;

public static class LocalTouchPadGeometry
{
	public static bool TryLayout(LocalPadBounds owner, int percent, out LocalPadBounds left, out LocalPadBounds right)
	{
		left = (right = default(LocalPadBounds));
		bool flag = ((percent < 12 || percent > 24) ? true : false);
		if (!flag)
		{
			int width = owner.Width;
			flag = ((width < 560 || width > 16384) ? true : false);
		}
		bool flag2 = flag;
		if (!flag2)
		{
			int height = owner.Height;
			flag2 = ((height < 360 || height > 16384) ? true : false);
		}
		bool flag3 = flag2;
		if (!flag3)
		{
			int x = owner.X;
			flag3 = ((x < -32768 || x > 32768) ? true : false);
		}
		bool flag4 = flag3;
		if (!flag4)
		{
			int y = owner.Y;
			flag4 = ((y < -32768 || y > 32768) ? true : false);
		}
		if (flag4)
		{
			return false;
		}
		int num = owner.Width * percent / 100;
		int num2 = Math.Min(230, owner.Height * 32 / 100);
		int y2 = owner.Y + owner.Height - num2 - 12;
		left = new LocalPadBounds(owner.X + 12, y2, num, num2);
		right = new LocalPadBounds(owner.X + owner.Width - num - 12, y2, num, num2);
		if (left.X + left.Width <= owner.X + owner.Width / 3)
		{
			return right.X >= owner.X + owner.Width * 2 / 3;
		}
		return false;
	}

	public static bool IsInLease(long now, long expires)
	{
		if (now >= 0 && expires > now)
		{
			return expires - now <= 3000;
		}
		return false;
	}
}
