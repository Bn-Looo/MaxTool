using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace MaxTool.App.Native;

internal sealed class OutsideClickWatcher : IDisposable
{
	private struct POINT
	{
		public int X;

		public int Y;
	}

	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private delegate nint HookProc(int code, nint wParam, nint lParam);

	private const int WhMouseLl = 14;

	private const int WmLButtonDown = 513;

	private const int WmRButtonDown = 516;

	private readonly nint _targetHwnd;

	private readonly Action _onOutsideClick;

	private HookProc? _proc;

	private nint _hook;

	private int _fired;

	public bool IsRunning => _hook != 0;

	public OutsideClickWatcher(nint targetHwnd, Action onOutsideClick)
	{
		_targetHwnd = targetHwnd;
		_onOutsideClick = onOutsideClick;
	}

	public void Start()
	{
		if (_hook == 0 && _targetHwnd != 0)
		{
			_fired = 0;
			if (_proc == null)
			{
				_proc = HandleHook;
			}
			_hook = SetWindowsHookExW(14, _proc, 0, 0u);
		}
	}

	private nint HandleHook(int code, nint wParam, nint lParam)
	{
		if (code >= 0 && _hook != 0)
		{
			nint num = wParam;
			int num2 = ((IntPtr)num).ToInt32();
			if ((num2 == 513 || num2 == 516) && Interlocked.CompareExchange(ref _fired, 1, 0) == 0)
			{
				if (GetCursorPos(out var lpPoint) && !IsInsideTarget(lpPoint))
				{
					_onOutsideClick();
				}
				else
				{
					Interlocked.Exchange(ref _fired, 0);
				}
			}
		}
		return CallNextHookEx(_hook, code, wParam, lParam);
	}

	private bool IsInsideTarget(POINT pt)
	{
		if (_targetHwnd == 0 || !IsWindow(_targetHwnd))
		{
			return true;
		}
		if (!GetWindowRect(_targetHwnd, out var lpRect))
		{
			return true;
		}
		if (pt.X >= lpRect.Left - 2 && pt.X <= lpRect.Right + 2 && pt.Y >= lpRect.Top - 2)
		{
			return pt.Y <= lpRect.Bottom + 2;
		}
		return false;
	}

	public void Dispose()
	{
		if (_hook != 0)
		{
			UnhookWindowsHookEx(_hook);
			_hook = 0;
		}
	}

	[DllImport("user32.dll", SetLastError = true)]
	private static extern nint SetWindowsHookExW(int idHook, HookProc lpfn, nint hMod, uint dwThreadId);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool UnhookWindowsHookEx(nint hhk);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool GetCursorPos(out POINT lpPoint);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

	[DllImport("user32.dll")]
	private static extern bool IsWindow(nint hWnd);
}
