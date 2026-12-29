using System;

namespace MaxTool.Core.Models;

[Flags]
public enum JoyConButtons : uint
{
	None = 0u,
	Y = 1u,
	X = 2u,
	B = 4u,
	A = 8u,
	RightSR = 0x10u,
	RightSL = 0x20u,
	R = 0x40u,
	ZR = 0x80u,
	Minus = 0x100u,
	Plus = 0x200u,
	RStick = 0x400u,
	LStick = 0x800u,
	Home = 0x1000u,
	Capture = 0x2000u,
	ChargingGrip = 0x8000u,
	Down = 0x10000u,
	Up = 0x20000u,
	Right = 0x40000u,
	Left = 0x80000u,
	LeftSR = 0x100000u,
	LeftSL = 0x200000u,
	L = 0x400000u,
	ZL = 0x800000u
}
