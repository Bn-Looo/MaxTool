namespace MaxTool.App.Native;

internal readonly record struct Ds4TouchState(bool Finger1Active, byte Finger1Id, ushort Finger1X, ushort Finger1Y, bool Finger2Active, byte Finger2Id, ushort Finger2X, ushort Finger2Y, bool ClickPressed);
