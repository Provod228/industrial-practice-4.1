namespace WebApplication1.Models;

public class AuditLog
{
    public int Id { get; set; }
    public string IpAddress { get; set; } = "";
    public string Action { get; set; } = "";
    public string? Details { get; set; }
    public int StatusCode { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}