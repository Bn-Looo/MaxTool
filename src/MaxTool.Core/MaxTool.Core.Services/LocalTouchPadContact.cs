using System;

namespace MaxTool.Core.Services;

public sealed class LocalTouchPadContact
{
	private int? _owner;

	public double X { get; private set; }

	public double Y { get; private set; }

	public bool Held
	{
		get
		{
			int? owner = _owner;
			return owner.HasValue;
		}
	}

	public bool TryBegin(int id, double x, double y)
	{
		if (Held || !double.IsFinite(x) || !double.IsFinite(y))
		{
			return false;
		}
		_owner = id;
		return TryMove(id, x, y);
	}

	public bool TryMove(int id, double x, double y)
	{
		if (_owner != id || !double.IsFinite(x) || !double.IsFinite(y))
		{
			return false;
		}
		X = Math.Clamp(x, -1.0, 1.0);
		Y = Math.Clamp(y, -1.0, 1.0);
		return true;
	}

	public bool Release(int id)
	{
		if (_owner != id)
		{
			return false;
		}
		Neutral();
		return true;
	}

	public void Neutral()
	{
		_owner = null;
		double num2 = (Y = 0.0);
		double x = num2;
		X = x;
	}
}
