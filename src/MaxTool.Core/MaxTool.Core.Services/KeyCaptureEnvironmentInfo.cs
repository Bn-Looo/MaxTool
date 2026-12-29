namespace MaxTool.Core.Services;

public sealed record KeyCaptureEnvironmentInfo(bool SelfElevated, bool RegisterHotKeyF13Ok, int RegisterHotKeyF13Error, bool GpdVendorHidConnected, string GpdVendorHidDevice, string GpdVendorHidError, string XInputBackend, int ConnectedXInputCount, bool GpdToolRunning, bool GpdToolElevated, bool GpdToolServiceRunning, string FirmwareX, string FirmwareK, bool InterceptPhysicalMenuButton, bool InterceptGuideMenuButton, bool KeyboardHookInstalled = false, long KeyboardHookHandle = 0L, long KeyboardHookHitCount = 0L, int KeyboardHookLastError = 0);
