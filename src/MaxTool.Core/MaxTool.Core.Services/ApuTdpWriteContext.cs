using System;
using System.Text.Json;

namespace MaxTool.Core.Services;

/// <summary>Pure APU power-epoch gate. A token belongs only to this service instance and
/// one observed AC/DC/APU context; no eGPU or display-source identity participates.</summary>
public sealed class ApuTdpWriteContext
{
    public const int ProtocolVersion = 10;
    private readonly object _gate = new();
    private bool? _onAc;
    private string _token = NewToken();
    private static string NewToken() => Guid.NewGuid().ToString("N");

    public (bool? OnAc, string Token) Observe(bool? onAc)
    {
        lock (_gate)
        {
            if (_onAc != onAc)
            {
                _onAc = onAc;
                _token = NewToken();
            }
            return (_onAc, _token);
        }
    }

    public void Invalidate()
    {
        lock (_gate) _token = NewToken();
    }

    public static bool TryReadExpected(JsonElement request, out bool? expectedOnAc, out string? expectedToken)
    {
        expectedOnAc = null;
        expectedToken = null;
        if (request.ValueKind != JsonValueKind.Object ||
            !request.TryGetProperty("expectedOnAc", out var power) ||
            (power.ValueKind != JsonValueKind.True && power.ValueKind != JsonValueKind.False) ||
            !request.TryGetProperty("expectedPowerContext", out var token) ||
            token.ValueKind != JsonValueKind.String) return false;
        string? value = token.GetString();
        if (!Guid.TryParseExact(value, "N", out _)) return false;
        expectedOnAc = power.GetBoolean();
        expectedToken = value;
        return true;
    }

    public bool Allows(bool? observedOnAc, bool? expectedOnAc, string? expectedToken)
    {
        lock (_gate)
        {
            var current = Observe(observedOnAc);
            return expectedOnAc.HasValue && current.OnAc == expectedOnAc &&
                !string.IsNullOrWhiteSpace(expectedToken) &&
                string.Equals(current.Token, expectedToken, StringComparison.Ordinal);
        }
    }
}
