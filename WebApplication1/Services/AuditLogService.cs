using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;

namespace WebApplication1.Services;

public class AuditLogService
{
    private readonly ApplicationDbContext _context;

    public AuditLogService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task LogAsync(string ipAddress, string action, int statusCode, string? details = null)
    {
        _context.AuditLogs.Add(new AuditLog
        {
            IpAddress = ipAddress,
            Action = action,
            StatusCode = statusCode,
            Details = details,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await _context.SaveChangesAsync();
    }

    public Task<int> CountAsync() => _context.AuditLogs.CountAsync();

    public Task<List<AuditLog>> GetLogsAsync(string? ipFilter = null, string? actionFilter = null,
        DateTime? dateFrom = null, DateTime? dateTo = null)
    {
        IQueryable<AuditLog> query = _context.AuditLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(ipFilter))
            query = query.Where(x => x.IpAddress.Contains(ipFilter.Trim()));
        if (!string.IsNullOrWhiteSpace(actionFilter))
            query = query.Where(x => x.Action.Contains(actionFilter.Trim()));

        // В представлении даты показываются в локальном времени сервера.
        if (dateFrom.HasValue)
        {
            DateTimeOffset start = new DateTimeOffset(dateFrom.Value.Date).ToUniversalTime();
            query = query.Where(x => x.CreatedAt >= start);
        }
        if (dateTo.HasValue && dateTo.Value.Date < DateTime.MaxValue.Date)
        {
            DateTimeOffset end = new DateTimeOffset(dateTo.Value.Date.AddDays(1)).ToUniversalTime();
            query = query.Where(x => x.CreatedAt < end);
        }

        return query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Take(500).ToListAsync();
    }
}
