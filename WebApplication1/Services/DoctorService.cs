using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Data;
using WebApplication1.Models;

namespace WebApplication1.Services;

public class DoctorService
{
    private readonly ApplicationDbContext _context;
    private const string SheetName = "Врачи";

    public DoctorService(ApplicationDbContext context)
    {
        _context = context;
    }

    private List<string> ValidateDoctor(Doctor doctor)
    {
        List<string> errors = new List<string>();

        if (string.IsNullOrWhiteSpace(doctor.Id))
        {
            errors.Add("Не указан ID врача.");
        }
        if (string.IsNullOrWhiteSpace(doctor.FullName))
        {
            errors.Add("Не указано ФИО врача.");
        }
        if (string.IsNullOrWhiteSpace(doctor.Office))
        {
            errors.Add("Не указан кабинет.");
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
            errors.Add($"Недопустимая специальность: {doctor.Speciality}.");
        }

        return errors;
    }
    
    private bool HasSameId(Doctor first, Doctor second)
    {
        return first.Id == second.Id;
    }

    private (List<Doctor>, List<string>) Parsing(string filePath)
    {
        using XLWorkbook workbook = new XLWorkbook(filePath);
        IXLWorksheet worksheet = workbook.Worksheet(SheetName);

        List<Doctor> doctors = new List<Doctor>();
        int lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 4;

        List<string> errors = new List<string>();
        
        for (int row = 5; row <= lastRow; row++)
        {
            if (worksheet.Row(row).IsEmpty())
                continue;

            Doctor doctor = new Doctor
            {
                Id = worksheet.Cell(row, 2).GetString().Trim(),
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
                errors.Add($"Строка {row}: {ex.Message}");
                continue;
            }
                
            List<string> validationErrors = ValidateDoctor(doctor);

            if (validationErrors.Count > 0)
            {
                foreach (string error in validationErrors)
                {
                    errors.Add($"Строка {row}: {error}");
                }
                continue;
            }
            
            if (doctors.Any(existing => HasSameId(existing, doctor)))
            {
                errors.Add($"Строка {row}: имеет одинаковый Id с другим врачом.");
                continue;
            }

            doctors.Add(doctor);
        }

        return (doctors, errors);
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
        (List<Doctor> Doctors, List<string> Errors) result =
            Parsing(filePath);

        HashSet<string> existingIds = (await _context.Doctors
                .AsNoTracking()
                .Select(d => d.Id)
                .ToListAsync())
            .ToHashSet();

        List<Doctor> toSave = new List<Doctor>();

        foreach (Doctor doctor in result.Doctors)
        {
            if (existingIds.Contains(doctor.Id))
            {
                result.Errors.Add(
                    $"Врач {doctor.Id}: запись уже существует в БД.");

                continue;
            }

            toSave.Add(doctor);
        }

        _context.Doctors.AddRange(toSave);
        await _context.SaveChangesAsync();

        return (toSave.Count, result.Errors);
    }
}