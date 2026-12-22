using WebApplication1.Services;

namespace WebApplication1.Middleware;

public class AuditMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditMiddleware> _logger;

    public AuditMiddleware(RequestDelegate next, ILogger<AuditMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopes)
    {
        int statusCode = StatusCodes.Status500InternalServerError;
        try
        {
            await _next(context);
            statusCode = context.Response.StatusCode;
        }
        finally
        {
            try
            {
                // Отдельный контекст не сохранит незавершённые изменения контроллера.
                await using var scope = scopes.CreateAsyncScope();
                AuditLogService audit = scope.ServiceProvider.GetRequiredService<AuditLogService>();
                string ip = context.Items["RealIp"]?.ToString()
                    ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                string action = context.Items["AuditAction"]?.ToString()
                    ?? $"{context.Request.Method} {context.Request.Path}";
                await audit.LogAsync(ip, action, statusCode, context.Items["AuditDetails"]?.ToString());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Не удалось записать аудит запроса {TraceId}", context.TraceIdentifier);
            }
        }
    }
}
