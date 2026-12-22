using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;
using static WebApplication1.Services.ImportErrorHelper;

namespace WebApplication1.Services;

public class AppointmentService
{
    private readonly ApplicationDbContext _context;
    private const string SheetName = "Записи";

    public AppointmentService(ApplicationDbContext context)
    {
        _context = context;
    }

    private static List<(int Row, Appointment Value)> Parsing(
        string filePath, ImportRun run, List<ImportError> errors)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet sheet = workbook.Worksheet(SheetName);
        List<(int Row, Appointment Value)> appointments = new List<(int Row, Appointment Value)>();
        HashSet<int> ids = new HashSet<int>();

        foreach (var row in sheet.RowsUsed())
        {
            int number = row.RowNumber();
            if (number < 5) continue;

            string Text(int column) => row.Cell(column).GetString().Trim();
            string idText = Text(2);
            // В конце учебного листа есть пояснение в отдельной ячейке B.
            if (row.CellsUsed().Count() == 1 &&
                idText.StartsWith("В файле есть ", StringComparison.Ordinal))
                continue;

            run.TotalRows++;
            int before = errors.Count;
            void Error(string code, string message) =>
                AddError(errors, SheetName, number, idText, code, message);

            if (!int.TryParse(idText, out int id) || id <= 0)
                Error("INVALID_ID", "ID записи должен быть положительным целым числом.");

            string slotId = Text(3);
            string patient = Text(4);
            string phone = Text(5);
            if (slotId.Length == 0) Error("MISSING_SLOT", "Не указан ID слота.");
            if (patient.Length == 0) Error("MISSING_PATIENT", "Не указан пациент.");
            if (phone.Length == 0) Error("MISSING_PHONE", "Не указан телефон.");

            if (!DateOnly.TryParseExact(Text(6), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateOnly date))
                Error("INVALID_DATE", "Укажите дату записи в формате yyyy-MM-dd.");

            AppointmentStatus? status = Text(7) switch
            {
                "Активна" => AppointmentStatus.Active,
                "Состоялась" => AppointmentStatus.Completed,
                "Отменена" => AppointmentStatus.Cancelled,
                _ => null
            };
            if (status == null)
            {
                Error("INVALID_STATUS", "Неизвестный статус записи.");
                continue;
            }
            if (errors.Count != before) continue;

            if (!ids.Add(id))
            {
                Error("DUPLICATE_ID", $"ID записи {id} повторяется в файле.");
                continue;
            }

            appointments.Add((number, new Appointment
            {
                Id = id,
                SlotId = slotId,
                Patient = patient,
                PhoneNumber = phone,
                AppointmentDate = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                Status = status.Value
            }));
        }

        return appointments;
    }

    public async Task<(int Saved, List<string> Errors)> ImportAsync(string filePath)
    {
        ImportRun run = new ImportRun
        {
            FileName = Path.GetFileName(filePath),
            StartedAt = DateTimeOffset.UtcNow
        };
        List<ImportError> errors = new List<ImportError>();
        List<(int Row, Appointment Value)> rows = Parsing(filePath, run, errors);
        var slotIds = rows.Select(r => r.Value.SlotId).Distinct().ToArray();
        var ids = rows.Select(r => r.Value.Id).ToArray();

        await using var transaction = await _context.Database.BeginTransactionAsync();
        // На время проверки вместимости и вставки блокируем конкурирующие записи.
        await _context.Database.ExecuteSqlRawAsync(
            """LOCK TABLE "Appointments" IN SHARE ROW EXCLUSIVE MODE""");

        var slots = await _context.Slots.AsNoTracking()
            .Where(s => slotIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var existingIds = (await _context.Appointments.Where(a => ids.Contains(a.Id))
            .Select(a => a.Id).ToListAsync()).ToHashSet();
        var used = await _context.Appointments
            .Where(a => slotIds.Contains(a.SlotId) && a.Status == AppointmentStatus.Active)
            .GroupBy(a => a.SlotId)
            .Select(g => new { SlotId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.SlotId, g => g.Count);

        HashSet<string> conflicts = new HashSet<string>();
        List<Appointment> toSave = new List<Appointment>();
        foreach (var (row, appointment) in rows)
        {
            string id = appointment.Id.ToString();
            string slotId = appointment.SlotId;
            if (existingIds.Contains(appointment.Id))
            {
                AddError(errors, SheetName, row, id, "EXISTING_ID", $"Запись {id} уже есть в БД.");
                continue;
            }

            if (!slots.TryGetValue(slotId, out var slot))
            {
                AddError(errors, SheetName, row, id, "UNKNOWN_SLOT", $"Слот {slotId} не найден.");
                continue;
            }

            if (DateOnly.FromDateTime(appointment.AppointmentDate) > slot.Date)
            {
                AddError(errors, SheetName, row, id, "LATE_DATE", "Дата записи позже даты приёма.");
                continue;
            }

            if (appointment.Status == AppointmentStatus.Active)
            {
                if (!slot.IsOpen)
                {
                    AddError(errors, SheetName, row, id, "CLOSED_SLOT", $"Слот {slotId} отменён.");
                    continue;
                }

                int count = used.GetValueOrDefault(slotId);
                if (count >= slot.Capacity)
                {
                    conflicts.Add(slotId);
                    AddError(errors, SheetName, row, id, "CAPACITY_EXCEEDED",
                        $"Слот {slotId}: превышена вместимость ({slot.Capacity}). Запись {id} отклонена.",
                        aggregate: true);
                    continue;
                }
                used[slotId] = count + 1;
            }
            toSave.Add(appointment);
        }

        run.SucceededRows = toSave.Count;
        run.FailedRows = run.TotalRows - toSave.Count;
        run.AggregateViolations = conflicts.Count;
        run.FinishedAt = DateTimeOffset.UtcNow;
        foreach (var error in errors) error.ImportRunId = run.Id;

        _context.Appointments.AddRange(toSave);
        _context.ImportRuns.Add(run);
        _context.ImportErrors.AddRange(errors);
        await _context.SaveChangesAsync();

        // Явные ID из Excel не продвигают счётчик PostgreSQL для новых записей.
        if (toSave.Count > 0)
        {
            await _context.Database.ExecuteSqlRawAsync("""
                SELECT setval(pg_get_serial_sequence('"Appointments"', 'Id'),
                    GREATEST(MAX("Id"), nextval(pg_get_serial_sequence('"Appointments"', 'Id'))))
                FROM "Appointments"
                """);
        }
        await transaction.CommitAsync();

        var messages = errors.OrderBy(e => e.RowNumber)
            .Select(e => $"Строка {e.RowNumber}: {e.Message}").ToList();
        return (toSave.Count, messages);
    }
}

