namespace WebApplication1.Models;

public enum Role
{
    Administrator = 1,  // Администратор
    Client = 2,         // Клиент
    Forbidden = 3       // Доступ запрещён
}

public class IpAccess
{
    public int Id { get; set; }
    
    public string IpAddress { get; set; } = "";
    public Role UserRole { get; set; } = Role.Client;
    public string Device { get; set; } = "";
    public string Comment { get; set; } = "";
    public int? TtlHours { get; set; } = null;

    public DateTimeOffset? ExpiresAt { get; set; }
}