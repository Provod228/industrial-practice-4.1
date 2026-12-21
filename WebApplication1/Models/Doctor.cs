namespace WebApplication1.Models;

public class Doctor
{
    public string Id { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Speciality { get; set; } = "";
    public string Office { get; set; } = "";
    public DayOfWeek[] OfficeDays { get; set; } = [];
}