using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;
using static WebApplication1.Services.ImportErrorHelper;

namespace WebApplication1.Services;

public class SlotService
{
    private readonly ApplicationDbContext _context;
    private const string SheetName = "Слоты";

    public SlotService(ApplicationDbContext context)
    {
        _context = context;
    }
    
    private static void ValidateSlot(Slot slot, Action<string, string> error)
    {
        if (string.IsNullOrWhiteSpace(slot.Id))
            error("MISSING_ID", "Не указан ID слота.");

        if (string.IsNullOrWhiteSpace(slot.DoctorId))
            error("MISSING_DOCTOR", "Не указан ID врача.");

        if (slot.StartTime >= slot.EndTime)
            error("INVALID_INTERVAL", "Начало приёма должно быть раньше окончания.");

        if (slot.Capacity <= 0)
            error("INVALID_CAPACITY", "Вместимость должна быть больше нуля.");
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
    
    private List<(int Row, Slot Value)> Parsing(
        string filePath, ImportRun run, List<ImportError> errors)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet worksheet = workbook.Worksheet(SheetName);

        List<(int Row, Slot Value)> slots = new();

        int lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 4;

        for (int row = 5; row <= lastRow; row++)
        {
            if (worksheet.Row(row).IsEmpty())
                continue;

            run.TotalRows++;
            int before = errors.Count;
            string id = worksheet.Cell(row, 2).GetString().Trim();
            void Error(string code, string message) =>
                AddError(errors, SheetName, row, id, code, message);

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
                Error("INVALID_DATE", "Дата не указана или имеет неверный формат.");
            }

            if (!TimeOnly.TryParseExact(
                    startText,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out TimeOnly startTime))
            {
                Error("INVALID_START", "Время начала не указано или имеет неверный формат.");
            }

            if (!TimeOnly.TryParseExact(
                    endText,
                    "HH:mm",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out TimeOnly endTime))
            {
                Error("INVALID_END", "Время окончания не указано или имеет неверный формат.");
            }

            if (!worksheet.Cell(row, 7).TryGetValue<int>(out int capacity))
            {
                Error("INVALID_CAPACITY", "Вместимость должна быть целым числом.");
            }

            if (statusText != "Открыт" && statusText != "Отменён")
            {
                Error("INVALID_STATUS", "Статус должен быть «Открыт» или «Отменён».");
            }

            if (errors.Count != before) continue;

            Slot slot = new Slot
            {
                Id = id,
                DoctorId = worksheet.Cell(row, 3).GetString().Trim(),
                Date = date,
                StartTime = startTime,
                EndTime = endTime,
                Capacity = capacity,
                IsOpen = statusText == "Открыт"
            };

            ValidateSlot(slot, Error);
            if (slots.Any(existing => existing.Value.Id == slot.Id))
                Error("DUPLICATE_ID", $"ID слота {slot.Id} повторяется в файле.");

            if (slots.Any(existing => SlotsOverlap(existing.Value, slot)))
                Error("OVERLAP_FILE", "Время пересекается с другим слотом врача.");

            if (errors.Count == before)
                slots.Add((row, slot));
        }

        return slots;
    }

    public async Task<(int Saved, List<string> Errors)> ImportAsync(
        string filePath)
    {
        ImportRun run = new()
        {
            FileName = Path.GetFileName(filePath),
            StartedAt = DateTimeOffset.UtcNow
        };
        List<ImportError> errors = new();
        List<(int Row, Slot Value)> rows = Parsing(filePath, run, errors);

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

        foreach (var (row, slot) in rows)
        {
            if (existingIds.Contains(slot.Id))
            {
                AddError(errors, SheetName, row, slot.Id, "EXISTING_ID",
                    $"Слот {slot.Id}: запись уже существует в БД.");

                continue;
            }

            if (!doctorIds.Contains(slot.DoctorId))
            {
                AddError(errors, SheetName, row, slot.Id, "UNKNOWN_DOCTOR",
                    $"Слот {slot.Id}: врач {slot.DoctorId} не найден.");

                continue;
            }

            if (existingSlots.Any(existing => SlotsOverlap(existing, slot)))
            {
                AddError(errors, SheetName, row, slot.Id, "OVERLAP_DB",
                    $"Слот {slot.Id}: пересечение с расписанием в БД.");

                continue;
            }

            toSave.Add(slot);
        }

        _context.Slots.AddRange(toSave);
        List<string> messages = PrepareReport(run, errors, toSave.Count);
        _context.ImportRuns.Add(run);
        _context.ImportErrors.AddRange(errors);
        await _context.SaveChangesAsync();

        return (toSave.Count, messages);
    }
}