using WebApplication1.Data;

using WebApplication1.Models;


namespace WebApplication1.Middleware;


public class AuditMiddleware

{

    private readonly RequestDelegate _next;


    public AuditMiddleware(RequestDelegate next) => _next = next;


    public async Task InvokeAsync(HttpContext context, ApplicationDbContext db)

    {

        var path = context.Request.Path.Value ?? "";


        // Не логируем статику и служебные эндпоинты

        if (path.StartsWith("/css") ||

            path.StartsWith("/lib") ||

            path.StartsWith("/js") ||

            path.StartsWith("/favicon") ||

            path.StartsWith("/health") ||

            path.StartsWith("/debug"))

        {

            await _next(context);

            return;

        }


        await _next(context);


        var action = context.Items["AuditAction"]?.ToString()

                     ?? $"{context.Request.Method} {context.Request.Path}";

        var details = context.Items["AuditDetails"]?.ToString();


        var entry = new AuditLog

        {

            IpAddress = context.Items["RealIp"]?.ToString() ?? "unknown",

            Action = action,

            Details = details,

            StatusCode = context.Response.StatusCode,

            CreatedAt = DateTimeOffset.UtcNow

        };


        db.AuditLogs.Add(entry);

        await db.SaveChangesAsync();

    }

}
