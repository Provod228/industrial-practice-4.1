using System.Globalization;
using ClosedXML.Excel;
using WebApplication1.Data;
using WebApplication1.Models;

namespace WebApplication1.Services;

public class SlotService
{
    private readonly ApplicationDbContext _context;

    public SlotService(ApplicationDbContext context)
    {
        _context = context;
    }
    
    
    public List<Slot> Parsing(string filePath)
    {
        using var workbook = new XLWorkbook(filePath);
        var worksheet = workbook.Worksheet("Слоты");

        var slots = new List<Slot>();
        int lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 4;

        for (int row = 5; row <= lastRow; row++)
        {
            if (worksheet.Row(row).IsEmpty())
                continue;

            var slot = new Slot
            {
                Id = worksheet.Cell(row, 2).GetString().Trim(),
                DoctorId = worksheet.Cell(row, 3).GetString().Trim(),
                Date = DateOnly.ParseExact(
                    worksheet.Cell(row, 4).GetString().Trim(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture),
                StartTime = TimeOnly.ParseExact(
                    worksheet.Cell(row, 5).GetString().Trim(),
                    "HH:mm",
                    CultureInfo.InvariantCulture),
                EndTime = TimeOnly.ParseExact(
                    worksheet.Cell(row, 6).GetString().Trim(),
                    "HH:mm",
                    CultureInfo.InvariantCulture),
                Capacity = worksheet.Cell(row, 7).GetValue<int>(),
                IsOpen = worksheet.Cell(row, 8).GetString().Trim() switch
                {
                    "Открыт" => true,
                    "Отменён" => false,
                    _ => throw new FormatException("Неизвестный статус слота.")
                },
                
            };
            
            slots.Add(slot);
        }

        return slots;
    }
    
}