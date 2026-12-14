namespace LaboratoryBooking.Services;

public sealed class SecurityAuditService
{
    private readonly SecurityDatabase _database;

    public SecurityAuditService(SecurityDatabase database)
    {
        _database = database;
    }

    public void Record(HttpContext context, string? userId, string action, string outcome, string? detail = null) =>
        _database.AddAuditEvent(
            userId,
            context.Connection.RemoteIpAddress?.ToString(),
            action,
            outcome,
            detail);

    public void RecordSystem(string? userId, string action, string outcome, string? detail = null) =>
        _database.AddAuditEvent(userId, null, action, outcome, detail);

    public IReadOnlyList<AuditEvent> GetRecent(int limit) => _database.GetRecentAuditEvents(limit);
}
