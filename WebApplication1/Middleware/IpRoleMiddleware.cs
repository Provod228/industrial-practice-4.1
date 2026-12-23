using Microsoft.EntityFrameworkCore;
using System.Net;
using WebApplication1.Data;
using WebApplication1.Models;

namespace WebApplication1.Middleware;

public class IpRoleMiddleware
{
    private readonly RequestDelegate _next;

    public IpRoleMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ApplicationDbContext db)
    {
        var clientIpStr = GetClientIp(context);
        context.Items["RealIp"] = clientIpStr;

        Console.WriteLine($"[IpRole] path={context.Request.Path} clientIp='{clientIpStr}'");

        var rule = await db.IpAccesses
            .Where(x => x.IpAddress == clientIpStr)
            .FirstOrDefaultAsync();

        Console.WriteLine($"[IpRole] rule found: {(rule != null ? rule.IpAddress + " role=" + rule.UserRole : "null")}");

        Role role;

        if (rule != null)
        {
            if (rule.ExpiresAt.HasValue && rule.ExpiresAt < DateTimeOffset.UtcNow)
                role = Role.Client;
            else
                role = rule.UserRole;
        }
        else
        {
            if (IsLoopback(clientIpStr))
                role = Role.Administrator;
            else
                role = Role.Client;
        }

        context.Items["UserRole"] = role;

        if (role == Role.Forbidden)
        {
            context.Response.StatusCode = 403;
 	    context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("Доступ запрещён");
            return;
        }

        await _next(context);
    }

    private static string GetClientIp(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;

        if (ip == null)
            return "unknown";

        if (IPAddress.IsLoopback(ip))
            return "127.0.0.1";

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        return ip.ToString();
    }

    private static bool IsLoopback(string ipStr)
    {
        if (string.IsNullOrWhiteSpace(ipStr) || ipStr == "unknown")
            return false;

        return ipStr == "127.0.0.1" || ipStr == "::1";
    }
}
