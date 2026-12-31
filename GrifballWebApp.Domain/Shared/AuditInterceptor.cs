using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GrifballWebApp.Domain.Shared;

public class AuditInterceptor : SaveChangesInterceptor
{
    private readonly ICurrentUserService _currentUserService;
    private readonly TimeProvider _time;

    /// <param name="currentUserService">Who is saving.</param>
    /// <param name="time">The clock rows are stamped by: the app's (the system's when none), so a row's times compare with the ones the app reads.</param>
    public AuditInterceptor(ICurrentUserService currentUserService, TimeProvider? time = null)
    {
        _currentUserService = currentUserService;
        _time = time ?? TimeProvider.System;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        SetAuditFields(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        SetAuditFields(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void SetAuditFields(DbContext? context)
    {
        if (context == null)
            return;

        var now = _time.GetUtcNow().UtcDateTime;
        var currentUserId = GetCurrentUserId();

        var auditableEntries = context.ChangeTracker.Entries<IAuditStamp>();

        foreach (var entry in auditableEntries)
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedByID = currentUserId;
                    entry.Entity.CreatedAt = now;
                    entry.Entity.ModifiedByID = currentUserId;
                    entry.Entity.ModifiedAt = now;
                    break;

                case EntityState.Modified:
                    // Don't update CreatedBy fields on modification
                    entry.Entity.ModifiedByID = currentUserId;
                    entry.Entity.ModifiedAt = now;
                    break;
            }
        }
    }

    private int? GetCurrentUserId()
    {
        return _currentUserService.GetCurrentUserId();
    }
}