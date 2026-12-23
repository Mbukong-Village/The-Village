using Api.Audit;
using Api.Data;
using Api.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Api.KidsZone;

public record PinStatus(bool PinSet, DateTimeOffset? LockedUntil);

// The answer to a PIN check. On PinIncorrect, TriesLeft says how many are left before the lock; on
// PinLocked, LockedUntil says when it ends.
public record PinCheck(KidsZoneError? Error, int? TriesLeft = null, DateTimeOffset? LockedUntil = null)
{
    public bool Ok => Error is null;
}

/*
 * The parent's Kids Zone PIN (SPEC.md Sprint 10, "The PIN" and "Wrong PINs and the lockout"). Only a
 * salted hash is stored (the same hasher Identity uses for passwords). Every check runs in one
 * transaction holding the pin row's lock, so guesses sent at once are counted one after another: 5 wrong
 * PINs lock entry for 5 minutes, right or wrong. The PIN is never stored, logged, audited or returned.
 */
public class KidsZonePinService(AppDbContext db, UserManager<User> users, AuditLog audit, TimeProvider time)
{
    private static readonly PasswordHasher<KidsZonePin> Hasher = new();

    public async Task<PinStatus> StatusAsync(Guid userId, CancellationToken ct = default)
    {
        var row = await db.KidsZonePins.AsNoTracking().SingleOrDefaultAsync(p => p.UserId == userId, ct);
        var now = time.GetUtcNow();
        return new PinStatus(row is not null, row is not null && KidsZoneRules.IsLocked(row.LockedUntil, now) ? row.LockedUntil : null);
    }

    // Set or change the PIN, with the account password. Clears any lockout. The PIN is checked first, so
    // a refused PIN doesn't spend a password check.
    public async Task<KidsZoneError?> SetAsync(Guid userId, string? pin, string? password, CancellationToken ct = default)
    {
        if (KidsZoneRules.CheckPin(pin) is { } invalid) return invalid;
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || string.IsNullOrEmpty(password) || !await users.CheckPasswordAsync(user, password))
            return KidsZoneError.PasswordIncorrect;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var row = await LockAsync(userId, ct);
                var changed = row is not null;
                if (row is null)
                {
                    row = new KidsZonePin { UserId = userId };
                    db.KidsZonePins.Add(row);
                }
                row.PinHash = Hasher.HashPassword(row, pin!);
                row.FailedAttempts = 0;
                row.LockedUntil = null;
                row.UpdatedAt = time.GetUtcNow();
                audit.Record(userId, AuditActions.KidsZonePinSet, "user", userId, new { changed });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return null;
            }
            // Two first PINs at once: the other one's row won. Go again as a change.
            catch (DbUpdateException e) when (attempt == 0 && e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    // Check a PIN (for leaving Kids Zone and for more watching time). Counts wrong PINs and locks.
    public async Task<PinCheck> CheckAsync(Guid userId, string? pin, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await LockAsync(userId, ct);
        if (row is null) return new PinCheck(KidsZoneError.PinNotSet);

        var now = time.GetUtcNow();
        if (KidsZoneRules.IsLocked(row.LockedUntil, now)) return new PinCheck(KidsZoneError.PinLocked, LockedUntil: row.LockedUntil);
        // The lock has ended: the count starts again from 0.
        if (row.LockedUntil is not null)
        {
            row.LockedUntil = null;
            row.FailedAttempts = 0;
        }

        var result = pin is null || pin.Length > KidsZoneRules.MaxPinLength
            ? PasswordVerificationResult.Failed
            : Hasher.VerifyHashedPassword(row, row.PinHash, pin);
        PinCheck answer;
        if (result != PasswordVerificationResult.Failed)
        {
            if (result == PasswordVerificationResult.SuccessRehashNeeded) row.PinHash = Hasher.HashPassword(row, pin!);
            row.FailedAttempts = 0;
            answer = new PinCheck(null);
        }
        else if (++row.FailedAttempts >= KidsZoneRules.MaxWrongPins)
        {
            row.FailedAttempts = 0;
            row.LockedUntil = now + KidsZoneRules.LockFor;
            audit.Record(userId, AuditActions.KidsZonePinLocked, "user", userId, new { minutes = KidsZoneRules.LockFor.TotalMinutes });
            answer = new PinCheck(KidsZoneError.PinLocked, LockedUntil: row.LockedUntil);
        }
        else
        {
            answer = new PinCheck(KidsZoneError.PinIncorrect, TriesLeft: KidsZoneRules.MaxWrongPins - row.FailedAttempts);
        }
        row.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return answer;
    }

    private Task<KidsZonePin?> LockAsync(Guid userId, CancellationToken ct) =>
        db.KidsZonePins.FromSql($"SELECT * FROM kids_zone_pins WHERE user_id = {userId} FOR UPDATE").SingleOrDefaultAsync(ct);
}
