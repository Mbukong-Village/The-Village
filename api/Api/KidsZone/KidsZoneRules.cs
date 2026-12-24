namespace Api.KidsZone;

public enum KidsZoneError
{
    PinInvalid,
    PinTooEasy,
    PinIncorrect,
    PasswordIncorrect,
    PinNotSet,
    PinLocked,
}

// The pure Kids Zone rules (SPEC.md Sprint 10). Never put a PIN in a message, log or audit entry.
public static class KidsZoneRules
{
    public const int MinPinLength = 4;
    public const int MaxPinLength = 6;
    public const int MaxWrongPins = 5;
    public static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5);

    // 4 to 6 ASCII digits (not other scripts' digits), and not too easy: one digit repeated, or a straight
    // run up or down (1234, 98765).
    public static KidsZoneError? CheckPin(string? pin)
    {
        if (pin is null || pin.Length is < MinPinLength or > MaxPinLength || !pin.All(char.IsAsciiDigit))
            return KidsZoneError.PinInvalid;
        if (pin.All(c => c == pin[0])) return KidsZoneError.PinTooEasy;
        var step = pin[1] - pin[0];
        if (step is 1 or -1 && Enumerable.Range(1, pin.Length - 1).All(i => pin[i] - pin[i - 1] == step))
            return KidsZoneError.PinTooEasy;
        return null;
    }

    // Still locked at `now`? A lock that has ended counts as no lock.
    public static bool IsLocked(DateTimeOffset? lockedUntil, DateTimeOffset now) => lockedUntil is { } until && until > now;
}
