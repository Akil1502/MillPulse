using System.Security.Claims;
using MillPulse.Api.Data;

namespace MillPulse.Api.Users;

public static class AuditLog
{
    /// <summary>
    /// Adds an entry to the context, to be saved with the change it records. A principal without a user id (the
    /// system, or the gateway) is recorded as the system.
    /// </summary>
    public static void Record(
        this MillDbContext db, ClaimsPrincipal? by, AuditAction action, DateTimeOffset at, string? target = null, string? details = null) =>
        db.Record(by?.UserId(), action, at, target, details);

    public static void Record(
        this MillDbContext db, int? userId, AuditAction action, DateTimeOffset at, string? target = null, string? details = null) =>
        db.AuditEntries.Add(new AuditEntry
        {
            At = at.ToUniversalTime(),
            UserId = userId,
            Action = action,
            Target = Trim(target, 80),
            Details = Trim(details, 300),
        });

    private static string? Trim(string? value, int length) =>
        value is null || value.Length <= length ? value : value[..(length - 1)] + "…";
}
