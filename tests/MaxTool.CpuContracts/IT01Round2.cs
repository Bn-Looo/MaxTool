using MaxTool.Core.Process;
internal static class IT01Round2
{
    internal static void Run(Action<bool,string> check)
    {
        // Test the actual host receipt transition, without opening any process.
        check(!GameXInputIsolator.RequiresConfirmation(false, 0), "IT02 acknowledged");
        foreach (var status in new uint[] { 258, uint.MaxValue, 128 })
        {
            bool pending = GameXInputIsolator.RequiresConfirmation(false, status);
            check(pending && GameXInputIsolator.RequiresConfirmation(pending, 0),
                "IT02 timeout/unknown cannot be overwritten by another result");
        }
        check(!GameXInputIsolator.CanForgetUnconfirmed(-1) &&
            !GameXInputIsolator.CanForgetUnconfirmed(1) &&
            GameXInputIsolator.CanForgetUnconfirmed(0), "IT02 only confirmed original exit clears uncertainty");
        var attempts = new Dictionary<int,DateTime>{{11,DateTime.UtcNow},{12,DateTime.UtcNow}};
        check(!GameXInputIsolator.RetireCompletedAttempt(attempts,11,false,true)
            && attempts.ContainsKey(11), "IT01 failed restore retains admission cooldown");
        check(!GameXInputIsolator.RetireCompletedAttempt(attempts,11,true,false)
            && attempts.ContainsKey(11), "IT01 unknown or replaced identity retains cooldown");
        check(GameXInputIsolator.RetireCompletedAttempt(attempts,11,true,true)
            && !attempts.ContainsKey(11) && attempts.ContainsKey(12), "IT01 completed lease clears only its own receipt");
        attempts[11]=DateTime.UtcNow;
        check(!GameXInputIsolator.RetireCompletedAttempt(attempts,11,false,true)
            && attempts.ContainsKey(11), "IT01 new failed attempt still obeys cooldown");
    }
}
