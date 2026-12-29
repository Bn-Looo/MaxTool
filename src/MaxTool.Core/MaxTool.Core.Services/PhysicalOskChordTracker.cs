using System;

namespace MaxTool.Core.Services;

public sealed class PhysicalOskChordTracker
{
	private struct PressMark
	{
		public bool Held;

		public long StampMs;
	}

	public const uint VkControl = 17u;

	public const uint VkLControl = 162u;

	public const uint VkRControl = 163u;

	public const uint VkLWin = 91u;

	public const uint VkRWin = 92u;

	public const uint VkO = 79u;

	public const ulong SyntheticChordBreakExtraInfo = 1212435266uL;

	public const long DefaultStaleModifierTimeoutMs = 4000L;

	private const int GenericCtrlSlot = 0;

	private const int LeftCtrlSlot = 1;

	private const int RightCtrlSlot = 2;

	private const int LeftWinSlot = 3;

	private const int RightWinSlot = 4;

	private const int LetterOSlot = 5;

	private readonly long _staleAfterMs;

	private readonly PressMark[] _marks = new PressMark[6];

	public bool IsSwallowedODown => _marks[5].Held;

	public PhysicalOskChordTracker(long staleModifierTimeoutMs = 4000L)
	{
		_staleAfterMs = ((staleModifierTimeoutMs > 0) ? staleModifierTimeoutMs : 4000);
	}

	public bool IsCtrlWinActive(long nowMs)
	{
		Sweep(nowMs);
		bool num = _marks[0].Held || _marks[1].Held || _marks[2].Held;
		bool flag = _marks[3].Held || _marks[4].Held;
		return num && flag;
	}

	public void Reset()
	{
		Array.Clear(_marks, 0, _marks.Length);
	}

	public PhysicalOskChordAction ProcessKeyEvent(uint vkCode, bool isKeyDown, bool isKeyUp, ulong extraInfo, bool isInjected, bool interceptEnabled, bool asyncCtrlDown, bool asyncWinDown, long nowMs)
	{
		if (extraInfo == 1212435266)
		{
			return PhysicalOskChordAction.PassThrough;
		}
		return vkCode switch
		{
			162u => TrackModifier(1, isKeyDown, isKeyUp, nowMs, clearGeneric: true), 
			163u => TrackModifier(2, isKeyDown, isKeyUp, nowMs, clearGeneric: true), 
			17u => TrackGenericCtrl(isKeyDown, isKeyUp, nowMs), 
			91u => TrackModifier(3, isKeyDown, isKeyUp, nowMs, clearGeneric: false), 
			92u => TrackModifier(4, isKeyDown, isKeyUp, nowMs, clearGeneric: false), 
			79u => HandleO(isKeyDown, isKeyUp, interceptEnabled, asyncCtrlDown, asyncWinDown, nowMs), 
			_ => PhysicalOskChordAction.PassThrough, 
		};
	}

	private PhysicalOskChordAction TrackGenericCtrl(bool isKeyDown, bool isKeyUp, long nowMs)
	{
		if (isKeyDown)
		{
			Hold(0, nowMs);
		}
		else if (isKeyUp)
		{
			_marks[0].Held = false;
			_marks[1].Held = false;
			_marks[2].Held = false;
		}
		return PhysicalOskChordAction.PassThrough;
	}

	private PhysicalOskChordAction TrackModifier(int slot, bool isKeyDown, bool isKeyUp, long nowMs, bool clearGeneric)
	{
		if (isKeyDown)
		{
			Hold(slot, nowMs);
		}
		else if (isKeyUp)
		{
			_marks[slot].Held = false;
			if (clearGeneric)
			{
				_marks[0].Held = false;
			}
		}
		return PhysicalOskChordAction.PassThrough;
	}

	private PhysicalOskChordAction HandleO(bool isKeyDown, bool isKeyUp, bool interceptEnabled, bool asyncCtrlDown, bool asyncWinDown, long nowMs)
	{
		Sweep(nowMs);
		if (isKeyUp)
		{
			if (!_marks[5].Held)
			{
				return PhysicalOskChordAction.PassThrough;
			}
			_marks[5] = default(PressMark);
			return PhysicalOskChordAction.SwallowKeyUp;
		}
		if (!interceptEnabled || !isKeyDown)
		{
			return PhysicalOskChordAction.PassThrough;
		}
		if (!IsCtrlWinActive(nowMs) && !(asyncCtrlDown && asyncWinDown))
		{
			return PhysicalOskChordAction.PassThrough;
		}
		if (_marks[5].Held)
		{
			_marks[5].StampMs = nowMs;
			return PhysicalOskChordAction.SwallowKeyDownRepeat;
		}
		Hold(5, nowMs);
		return PhysicalOskChordAction.SwallowKeyDownAndTrigger;
	}

	private void Hold(int slot, long nowMs)
	{
		_marks[slot].Held = true;
		_marks[slot].StampMs = nowMs;
	}

	private void Sweep(long nowMs)
	{
		for (int i = 0; i < _marks.Length; i++)
		{
			if (_marks[i].Held && IsStale(_marks[i].StampMs, nowMs))
			{
				_marks[i].Held = false;
			}
		}
	}

	private bool IsStale(long pressedAtMs, long nowMs)
	{
		long num = nowMs - pressedAtMs;
		if (num >= 0)
		{
			return num > _staleAfterMs;
		}
		return true;
	}
}
