namespace WebApplication1.Models;

public class Slot
{
    public string Id { get; set; } = "";
    public string DoctorId { get; set; } = "";
    
    public DateOnly Date { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    
    public int Capacity { get; set; } = 1;
    public bool IsOpen  { get; set; } = true;
    
    public Doctor Doctor { get; set; } = null!;
}