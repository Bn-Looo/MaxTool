using System.Linq;
using MaxTool.Core.Injection;
using MaxTool.Core.Services;

internal static class CoreRewriteBatch20Checks
{
    public static void Run(Action<bool, string> verify)
    {
        verify(FrontendFocusArbitrator.ShouldEngageCloseFocusShield(true, -1, false) &&
               FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 100, true) &&
               FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 350, false) &&
               FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 0, false),
            "The close-focus shield engages on held input, Escape, or a recent release.");
        verify(!FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, 351, false) &&
               !FrontendFocusArbitrator.ShouldEngageCloseFocusShield(false, -2, false),
            "The shield ignores stale or negative release times.");

        verify(FrontendFocusArbitrator.ResolveActiveUiTarget(true, true, true, true, false) == "qam",
            "The side panel wins when both surfaces can take the pad.");
        verify(FrontendFocusArbitrator.ResolveActiveUiTarget(false, false, true, false, true) == "console",
            "The main window can take the pad when nothing is in the foreground.");
        verify(FrontendFocusArbitrator.ResolveActiveUiTarget(true, false, true, true, false, qamBlockedByElevation: true) == "qam" &&
               FrontendFocusArbitrator.ResolveActiveUiTarget(true, false, true, true, false, qamSilentSummon: true) == "qam",
            "Elevation-blocked or summon-without-activation panels still own the pad.");
        verify(FrontendFocusArbitrator.ResolveActiveUiTarget(true, true, true, true, false, touchKeyboardVisible: true) is null,
            "The system touch keyboard suppresses both MaxTool surfaces.");
        verify(FrontendFocusArbitrator.ResolveActiveUiTarget(false, false, false, false, false) is null,
            "No visible surface gives no target.");

        verify(FrontendFocusArbitrator.ShouldReassertQamForeground(true, 100, 42, false) &&
               !FrontendFocusArbitrator.ShouldReassertQamForeground(true, 450, 42, false) &&
               !FrontendFocusArbitrator.ShouldReassertQamForeground(true, 100, 0, false) &&
               !FrontendFocusArbitrator.ShouldReassertQamForeground(true, 100, 42, true),
            "Foreground reassert only fires inside the grace window with a foreign foreground window.");

        verify(FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 7, 5, false),
            "An external foreground window outside the grace window dismisses the side panel.");
        verify(!FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 0, 7, 5, false) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 0, 5, false) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 5, 5, false) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 7, 5, false, expectedWindow: 99) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 7, 5, false, activeIsElevated: true) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 200, 99, 7, 5, false) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 7, 5, true) &&
               !FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(false, 500, 99, 7, 5, false),
            "Missing, self, unchanged, elevated, early, tabtip and hidden states never dismiss.");
        verify(FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, 500, 99, 7, 5, false, activeIsElevated: true, ownIsElevated: true),
            "An elevated MaxTool still yields to another elevated window.");
        verify(!FrontendFocusArbitrator.ShouldAutoDismissQamOnExternalForeground(true, double.NaN, 99, 7, 5, false),
            "A non-finite duration is never treated as elapsed time.");

        int vram = DxgiVramDetector.TryDetectDedicatedVramMb();
        verify(vram >= 0, "DXGI VRAM detection returns a non-negative megabyte count.");
    }
}
