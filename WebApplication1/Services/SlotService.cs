using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;

namespace WebApplication1.Services;

public class SlotService
{
    private readonly ApplicationDbContext _context;
    private const string SheetName = "Слоты";

    public SlotService(ApplicationDbContext context)
    {
        _context = context;
    }
    
    private List<string> ValidateSlot(Slot slot)
    {
        List<string> errors = new List<string>();

        if (string.IsNullOrWhiteSpace(slot.Id))
            errors.Add("Не указан ID слота.");

        if (string.IsNullOrWhiteSpace(slot.DoctorId))
            errors.Add("Не указан ID врача.");

        if (slot.StartTime >= slot.EndTime)
            errors.Add("Начало приёма должно быть раньше окончания.");

        if (slot.Capacity <= 0)
            errors.Add("Вместимость должна быть больше нуля.");

        return errors;
    }
    
    private bool SlotsOverlap(Slot first, Slot second)
    {
        return first.IsOpen
               && second.IsOpen
               && first.DoctorId == second.DoctorId
               && first.Date == second.Date
               && first.StartTime < second.EndTime
               && second.StartTime < first.EndTime;
    }
    
    private (List<Slot> Slots, List<string> Errors) Parsing(string filePath)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet worksheet = workbook.Worksheet(SheetName);

        List<Slot> slots = new List<Slot>();
        List<string> errors = new List<string>();

        int lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 4;

        for (int row = 5; row <= lastRow; row++)
        {
            if (worksheet.Row(row).IsEmpty())
                continue;

            List<string> rowErrors = new List<string>();

            string dateText = worksheet.Cell(row, 4).GetString().Trim();
            string startText = worksheet.Cell(row, 5).GetString().Trim();
            string endText = worksheet.Cell(row, 6).GetString().Trim();
            string statusText = worksheet.Cell(row, 8).GetString().Trim();

            if (!DateOnly.TryParseExact(
                    dateText,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly date))
            {
                rowErrors.Add("Дата не указана или имеет неверный формат.");
            }

            if (!TimeOnly.TryParseExact(
                    startText,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out TimeOnly startTime))
            {
                rowErrors.Add("Время начала не указано или имеет неверный формат.");
            }

            if (!TimeOnly.TryParseExact(
                    endText,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out TimeOnly endTime))
            {
                rowErrors.Add("Время окончания не указано или имеет неверный формат.");
            }

            if (!worksheet.Cell(row, 7).TryGetValue<int>(out int capacity))
            {
                rowErrors.Add("Вместимость должна быть целым числом.");
            }

            if (statusText != "Открыт" && statusText != "Отменён")
            {
                rowErrors.Add("Статус должен быть «Открыт» или «Отменён».");
            }

            // При ошибках преобразования объект пока не создаём.
            if (rowErrors.Count > 0)
            {
                foreach (string error in rowErrors)
                    errors.Add($"Строка {row}: {error}");

                continue;
            }

            Slot slot = new Slot
            {
                Id = worksheet.Cell(row, 2).GetString().Trim(),
                DoctorId = worksheet.Cell(row, 3).GetString().Trim(),
                Date = date,
                StartTime = startTime,
                EndTime = endTime,
                Capacity = capacity,
                IsOpen = statusText == "Открыт"
            };

            rowErrors.AddRange(ValidateSlot(slot));

            if (slots.Any(existing => existing.Id == slot.Id))
            {
                rowErrors.Add($"ID слота {slot.Id} повторяется.");
            }

            if (slots.Any(existing => SlotsOverlap(existing, slot)))
            {
                rowErrors.Add("Время пересекается с другим слотом врача.");
            }

            if (rowErrors.Count > 0)
            {
                foreach (string error in rowErrors)
                    errors.Add($"Строка {row}: {error}");

                continue;
            }

            slots.Add(slot);
        }

        return (slots, errors);
    }
    
    public async Task<(int Saved, List<string> Errors)> ImportAsync(
        string filePath)
    {
        (List<Slot> Slots, List<string> Errors) result = Parsing(filePath);

        HashSet<string> doctorIds = (await _context.Doctors
                .AsNoTracking()
                .Select(d => d.Id)
                .ToListAsync())
            .ToHashSet();

        List<Slot> existingSlots = await _context.Slots
            .AsNoTracking()
            .ToListAsync();

        HashSet<string> existingIds = existingSlots
            .Select(s => s.Id)
            .ToHashSet();

        List<Slot> toSave = new List<Slot>();

        foreach (Slot slot in result.Slots)
        {
            if (existingIds.Contains(slot.Id))
            {
                result.Errors.Add(
                    $"Слот {slot.Id}: запись уже существует в БД.");

                continue;
            }

            if (!doctorIds.Contains(slot.DoctorId))
            {
                result.Errors.Add(
                    $"Слот {slot.Id}: врач {slot.DoctorId} не найден.");

                continue;
            }

            if (existingSlots.Any(existing => SlotsOverlap(existing, slot)))
            {
                result.Errors.Add(
                    $"Слот {slot.Id}: пересечение с расписанием в БД.");

                continue;
            }

            toSave.Add(slot);
        }

        _context.Slots.AddRange(toSave);
        await _context.SaveChangesAsync();

        return (toSave.Count, result.Errors);
    }
}