namespace WebApplication1.Models;

public enum AppointmentStatus
{
    Active = 1,     // Активна
    Completed = 2,  // Состоялась
    Cancelled = 3   // Отменена
}

public class Appointment
{
    public int Id { get; set; }
    public string SlotId { get; set; } = "";
    public string Patient { get; set; } = "";
    public string PhoneNumber { get; set; } = "";
    public DateTime AppointmentDate { get; set; }
    public AppointmentStatus Status { get; set; }
        = AppointmentStatus.Active;
    
    public Slot Slot { get; set; } = null!;
}