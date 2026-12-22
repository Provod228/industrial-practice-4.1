using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Middleware;
using WebApplication1.Models;
using WebApplication1.Services;
using IpAccess = WebApplication1.Models.IpAccess;

var builder = WebApplication.CreateBuilder(args);

// 1. Подключение к PostgreSQL
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// 2. Настройка доверия заголовкам от Nginx
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("172.16.0.0"), 12));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("192.168.0.0"), 16));
    options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(System.Net.IPAddress.Parse("10.0.0.0"), 8));
    options.ForwardLimit = null;
});

builder.Services.AddControllersWithViews();
builder.Services.AddScoped<DoctorService>();
builder.Services.AddScoped<SlotService>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<IpAccessService>();
builder.Services.AddScoped<AuditLogService>();

var app = builder.Build();

// 3. Middleware (порядок критически важен!)
app.UseForwardedHeaders();
app.UseMiddleware<AuditMiddleware>();
app.UseMiddleware<IpRoleMiddleware>();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthorization();

// Conventional routing (для HomeController)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

// ⚠️ ВАЖНО: Attribute routing (для AdminController с [Route("Admin")])
app.MapControllers();

// Healthcheck
app.MapGet("/health", () => Results.Ok(new { status = "healthy", time = DateTime.UtcNow }));

// Debug endpoint
app.MapGet("/debug", (HttpContext ctx) =>
{
    var headers = new Dictionary<string, string>();
    foreach (var h in ctx.Request.Headers)
    {
        headers[h.Key] = h.Value.ToString();
    }
    return Results.Ok(new
    {
        RemoteIpAddress = ctx.Connection.RemoteIpAddress?.ToString(),
        LocalIpAddress = ctx.Connection.LocalIpAddress?.ToString(),
        Headers = headers
    });
});

// 4. Применение миграций и стартовые данные
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    db.Database.Migrate();

    if (!db.IpAccesses.Any())
{
    db.IpAccesses.AddRange(
        // === Админы (ВМ / твой ПК) ===
        new IpAccess
        {
            IpAddress = "127.0.0.1",
            UserRole = Role.Administrator,
            Device = "ВМ (localhost)",
            Comment = "Полный доступ к админ-панели",
            TtlHours = null,
            ExpiresAt = null
        },
        new IpAccess
        {
            IpAddress = "192.168.0.213",
            UserRole = Role.Administrator,
            Device = "ПК (Wi-Fi)",
            Comment = "Админ с хоста по LAN-IP",
            TtlHours = null,
            ExpiresAt = null
        },
        new IpAccess
        {
            IpAddress = "192.168.0.180",
            UserRole = Role.Administrator,
            Device = "ПК (Ethernet)",
            Comment = "Админ с хоста по кабелю",
            TtlHours = null,
            ExpiresAt = null
        }

        // Телефон и «сосед» НЕ сидим заранее:
        // IP телефона меняется DHCP → добавляешь через /Admin/IpAccess с TTL.
        // Соседа тоже добавляешь вручную как Forbidden, когда узнаешь IP.
    );
    db.SaveChanges();
}
}

app.Run();
