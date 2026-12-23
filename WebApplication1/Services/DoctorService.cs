using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;
using static WebApplication1.Services.ImportErrorHelper;

namespace WebApplication1.Services;

public class DoctorService
{
    private readonly ApplicationDbContext _context;
    private const string SheetName = "Врачи";

    public DoctorService(ApplicationDbContext context)
    {
        _context = context;
    }

    private static void ValidateDoctor(Doctor doctor, Action<string, string> error)
    {
        if (string.IsNullOrWhiteSpace(doctor.Id))
        {
            error("MISSING_ID", "Не указан ID врача.");
        }
        if (string.IsNullOrWhiteSpace(doctor.FullName))
        {
            error("MISSING_NAME", "Не указано ФИО врача.");
        }
        if (string.IsNullOrWhiteSpace(doctor.Office))
        {
            error("MISSING_OFFICE", "Не указан кабинет.");
        }

        string[] specialities =
        {
            "Терапевт",
            "Кардиолог",
            "Офтальмолог",
            "Дерматолог",
            "Хирург"
        };
        
        // Проверяет, есть нужная специальность, для этой поликлиники
        if (!specialities.Contains(doctor.Speciality))
        {
            error("INVALID_SPECIALITY", $"Недопустимая специальность: {doctor.Speciality}.");
        }
    }
    
    private List<(int Row, Doctor Value)> Parsing(
        string filePath, ImportRun run, List<ImportError> errors)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet worksheet = workbook.Worksheet(SheetName);

        List<(int Row, Doctor Value)> doctors = new();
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

            Doctor doctor = new Doctor
            {
                Id = id,
                FullName = worksheet.Cell(row, 3).GetString().Trim(),
                Speciality = worksheet.Cell(row, 4).GetString().Trim(),
                Office = worksheet.Cell(row, 5).GetString().Trim()
            };
            
            try
            {
                doctor.OfficeDays = ParseOfficeDays(
                    worksheet.Cell(row, 6).GetString().Trim());
            }
            catch (FormatException ex)
            {
                Error("INVALID_OFFICE_DAYS", ex.Message);
            }

            ValidateDoctor(doctor, Error);
            if (doctors.Any(existing => existing.Value.Id == doctor.Id))
                Error("DUPLICATE_ID", $"ID врача {doctor.Id} повторяется в файле.");

            if (errors.Count == before)
                doctors.Add((row, doctor));
        }

        return doctors;
    }

    private DayOfWeek[] ParseOfficeDays(string value)
    {
        string[] names = { "Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс" };

        DayOfWeek[] days = {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday,
            DayOfWeek.Saturday,
            DayOfWeek.Sunday
        };

        List<DayOfWeek> result = new List<DayOfWeek>();

        // Приводим разные виды тире к обычному дефису.
        value = value.Replace('–', '-').Replace('—', '-');

        foreach (string part in value.Split(',', StringSplitOptions.TrimEntries))
        {
            string[] bounds = part.Split('-', StringSplitOptions.TrimEntries);

            if (bounds.Length > 2)
                throw new FormatException($"Некорректные дни приёма: {part}");

            int start = Array.IndexOf(names, bounds[0]);
            int end = bounds.Length == 2
                ? Array.IndexOf(names, bounds[1])
                : start;

            if (start == -1 || end == -1 || end < start)
                throw new FormatException($"Некорректные дни приёма: {part}");

            for (int i = start; i <= end; i++)
            {
                result.Add(days[i]);
            }
        }

        return result.Distinct().ToArray();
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
        var rows = Parsing(filePath, run, errors);

        HashSet<string> existingIds = (await _context.Doctors
                .AsNoTracking()
                .Select(d => d.Id)
                .ToListAsync())
            .ToHashSet();

        List<Doctor> toSave = new List<Doctor>();

        foreach (var (row, doctor) in rows)
        {
            if (existingIds.Contains(doctor.Id))
            {
                AddError(errors, SheetName, row, doctor.Id, "EXISTING_ID",
                    $"Врач {doctor.Id}: запись уже существует в БД.");

                continue;
            }

            toSave.Add(doctor);
        }

        _context.Doctors.AddRange(toSave);
        List<string> messages = PrepareReport(run, errors, toSave.Count);
        _context.ImportRuns.Add(run);
        _context.ImportErrors.AddRange(errors);
        await _context.SaveChangesAsync();

        return (toSave.Count, messages);
    }
}