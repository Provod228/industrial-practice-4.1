using Microsoft.AspNetCore.Mvc;

using Microsoft.EntityFrameworkCore;

using WebApplication1.Data;

using WebApplication1.Models;

using WebApplication1.Services;


namespace WebApplication1.Controllers;


[Route("Admin")]

public class AdminController : Controller

{

    private readonly ApplicationDbContext _db;

    private readonly AuditLogService _audit;


    public AdminController(ApplicationDbContext db, AuditLogService audit)

    {

        _db = db;

        _audit = audit;

    }


    private IActionResult? CheckAdmin()

    {

        var role = (Role)(HttpContext.Items["UserRole"] ?? Role.Client);

        return role != Role.Administrator ? StatusCode(403, "Только для администратора") : null;

    }


    private void SetAudit(string action, string? details = null)

    {

        HttpContext.Items["AuditAction"] = action;

        if (details != null) HttpContext.Items["AuditDetails"] = details;

    }


    [HttpGet("")]

    public async Task<IActionResult> Index()

    {

        if (CheckAdmin() is { } r) return r;


        ViewBag.DoctorsCount = await _db.Doctors.CountAsync();

        ViewBag.SlotsCount = await _db.Slots.CountAsync();

        ViewBag.AppointmentsCount = await _db.Appointments.CountAsync();

        ViewBag.ActiveAppointments = await _db.Appointments.CountAsync(a => a.Status == AppointmentStatus.Active);

        ViewBag.IpRulesCount = await _db.IpAccesses.CountAsync();

        ViewBag.AuditEntriesCount = await _audit.CountAsync();


        return View();

    }


    [HttpGet("Doctors")]

    public async Task<IActionResult> Doctors()

    {

        if (CheckAdmin() is { } r) return r;

        var list = await _db.Doctors.OrderBy(d => d.FullName).ToListAsync();

        return View(list);

    }


    [HttpPost("Doctors/Add")]

    public async Task<IActionResult> AddDoctor(string id, string fullName, string speciality, string office, string officeDays)

    {

        if (CheckAdmin() is { } r) return r;


        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(fullName))

        {

            TempData["Error"] = "ID и ФИО обязательны";

            SetAudit("ADD_DOCTOR_FAILED", $"id={id}");

            return RedirectToAction(nameof(Doctors));

        }


        if (await _db.Doctors.AnyAsync(d => d.Id == id))

        {

            TempData["Error"] = $"Врач с ID {id} уже есть";

            SetAudit("ADD_DOCTOR_FAILED", $"id={id} already exists");

            return RedirectToAction(nameof(Doctors));

        }


        var days = ParseOfficeDays(officeDays);


        _db.Doctors.Add(new Doctor

        {

            Id = id.Trim(),

            FullName = fullName.Trim(),

            Speciality = speciality?.Trim() ?? "",

            Office = office?.Trim() ?? "",

            OfficeDays = days

        });

        await _db.SaveChangesAsync();


        SetAudit("ADD_DOCTOR", $"id={id}, name={fullName}");

        TempData["Ok"] = $"Врач {fullName} добавлен";

        return RedirectToAction(nameof(Doctors));

    }


    [HttpPost("Doctors/Remove")]

    public async Task<IActionResult> RemoveDoctor(string id)

    {

        if (CheckAdmin() is { } r) return r;

        var doc = await _db.Doctors.FindAsync(id);

        if (doc != null)

        {

            _db.Doctors.Remove(doc);

            await _db.SaveChangesAsync();

            SetAudit("REMOVE_DOCTOR", $"id={id}");

            TempData["Ok"] = "Врач удалён";

        }

        return RedirectToAction(nameof(Doctors));

    }


    [HttpGet("Slots")]

    public async Task<IActionResult> Slots(string? doctorId)

    {

        if (CheckAdmin() is { } r) return r;


        var doctors = await _db.Doctors.OrderBy(d => d.FullName).ToListAsync();

        ViewBag.Doctors = doctors;


        if (string.IsNullOrEmpty(doctorId) && doctors.Any())

            doctorId = doctors.First().Id;


        var slots = string.IsNullOrEmpty(doctorId)

            ? new List<Slot>()

            : await _db.Slots

                .Where(s => s.DoctorId == doctorId)

                .OrderBy(s => s.Date).ThenBy(s => s.StartTime)

                .ToListAsync();


        ViewBag.DoctorId = doctorId;

        return View(slots);

    }


    [HttpPost("Slots/Add")]

    public async Task<IActionResult> AddSlot(

        string id, string doctorId, DateOnly date,

        TimeOnly startTime, TimeOnly endTime, int capacity = 1)

    {

        if (CheckAdmin() is { } r) return r;


        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(doctorId))

        {

            TempData["Error"] = "ID слота и врач обязательны";

            SetAudit("ADD_SLOT_FAILED", $"id={id}");

            return RedirectToAction(nameof(Slots), new { doctorId });

        }


        if (await _db.Slots.AnyAsync(s => s.Id == id))

        {

            TempData["Error"] = $"Слот {id} уже существует";

            SetAudit("ADD_SLOT_FAILED", $"id={id} already exists");

            return RedirectToAction(nameof(Slots), new { doctorId });

        }


        if (!await _db.Doctors.AnyAsync(d => d.Id == doctorId))

        {

            TempData["Error"] = "Врач не найден";

            SetAudit("ADD_SLOT_FAILED", $"doctor={doctorId} not found");

            return RedirectToAction(nameof(Slots), new { doctorId });

        }


        _db.Slots.Add(new Slot

        {

            Id = id.Trim(),

            DoctorId = doctorId,

            Date = date,

            StartTime = startTime,

            EndTime = endTime,

            Capacity = capacity < 1 ? 1 : capacity,

            IsOpen = true

        });

        await _db.SaveChangesAsync();


        SetAudit("ADD_SLOT", $"id={id}, doctor={doctorId}, date={date}");

        TempData["Ok"] = $"Слот {id} добавлен";

        return RedirectToAction(nameof(Slots), new { doctorId });

    }


    [HttpPost("Slots/Cancel")]

    public async Task<IActionResult> CancelSlot(string slotId)

    {

        if (CheckAdmin() is { } r) return r;

        var slot = await _db.Slots.FirstOrDefaultAsync(s => s.Id == slotId);

        if (slot != null)

        {

            slot.IsOpen = false;

            await _db.SaveChangesAsync();

            SetAudit("CANCEL_SLOT", $"slot={slotId}");

            TempData["Ok"] = $"Слот {slotId} отменён";

        }

        return RedirectToAction(nameof(Slots), new { doctorId = slot?.DoctorId });

    }


    [HttpPost("Slots/Open")]

    public async Task<IActionResult> OpenSlot(string slotId)

    {

        if (CheckAdmin() is { } r) return r;

        var slot = await _db.Slots.FirstOrDefaultAsync(s => s.Id == slotId);

        if (slot != null)

        {

            slot.IsOpen = true;

            await _db.SaveChangesAsync();

            SetAudit("OPEN_SLOT", $"slot={slotId}");

            TempData["Ok"] = $"Слот {slotId} снова открыт";

        }

        return RedirectToAction(nameof(Slots), new { doctorId = slot?.DoctorId });

    }


    [HttpGet("Appointments")]

    public async Task<IActionResult> Appointments(string? doctorId, AppointmentStatus? status)

    {

        if (CheckAdmin() is { } r) return r;


        var doctors = await _db.Doctors.OrderBy(d => d.FullName).ToListAsync();

        ViewBag.Doctors = doctors;

        ViewBag.DoctorId = doctorId;

        ViewBag.Status = status;


        var query = _db.Appointments.Include(a => a.Slot).AsQueryable();


        if (!string.IsNullOrEmpty(doctorId))

            query = query.Where(a => a.Slot!.DoctorId == doctorId);


        if (status.HasValue)

            query = query.Where(a => a.Status == status.Value);


        var list = await query

            .OrderByDescending(a => a.AppointmentDate)

            .Take(200)

            .ToListAsync();


        return View(list);

    }


    [HttpPost("Appointments/Cancel")]

    public async Task<IActionResult> CancelAppointment(int id)

    {

        if (CheckAdmin() is { } r) return r;

        var apt = await _db.Appointments.FindAsync(id);

        if (apt != null)

        {

            apt.Status = AppointmentStatus.Cancelled;

            await _db.SaveChangesAsync();

            SetAudit("CANCEL_APPOINTMENT", $"id={id}, slot={apt.SlotId}");

            TempData["Ok"] = "Запись отменена";

        }

        return RedirectToAction(nameof(Appointments));

    }


    [HttpPost("Appointments/Complete")]

    public async Task<IActionResult> CompleteAppointment(int id)

    {

        if (CheckAdmin() is { } r) return r;

        var apt = await _db.Appointments.FindAsync(id);

        if (apt != null)

        {

            apt.Status = AppointmentStatus.Completed;

            await _db.SaveChangesAsync();

            SetAudit("COMPLETE_APPOINTMENT", $"id={id}, slot={apt.SlotId}");

            TempData["Ok"] = "Визит отмечен";

        }

        return RedirectToAction(nameof(Appointments));

    }


    [HttpGet("Schedule")]

    public async Task<IActionResult> Schedule(string? doctorId)

    {

        if (CheckAdmin() is { } r) return r;


        var doctors = await _db.Doctors.OrderBy(d => d.FullName).ToListAsync();

        ViewBag.Doctors = doctors;


        if (string.IsNullOrEmpty(doctorId) && doctors.Any())

            doctorId = doctors.First().Id;


        var slots = await _db.Slots

            .Where(s => s.DoctorId == doctorId)

            .OrderBy(s => s.Date).ThenBy(s => s.StartTime)

            .ToListAsync();


        var slotIds = slots.Select(s => s.Id).ToList();

        var appointments = await _db.Appointments

            .Where(a => slotIds.Contains(a.SlotId))

            .Include(a => a.Slot)

            .ToListAsync();


        ViewBag.DoctorId = doctorId;

        ViewBag.Slots = slots;

        ViewBag.Appointments = appointments;


        return View();

    }


    [HttpPost("Schedule/CancelSlot")]

    public async Task<IActionResult> ScheduleCancelSlot(string slotId)

        => await CancelSlot(slotId);


    [HttpPost("Schedule/MarkCompleted")]

    public async Task<IActionResult> MarkCompleted(int appointmentId)

        => await CompleteAppointment(appointmentId);


    [HttpGet("IpAccess")]

    public async Task<IActionResult> IpAccess()

    {

        if (CheckAdmin() is { } r) return r;

        var rules = await _db.IpAccesses.OrderBy(x => x.IpAddress).ToListAsync();

        return View(rules);

    }


    [HttpPost("IpAccess/Add")]

    public async Task<IActionResult> AddIp(string ip, Role role, int? ttlHours, string device, string comment)

    {

        if (CheckAdmin() is { } r) return r;


        ip = (ip ?? "").Trim();

        if (string.IsNullOrEmpty(ip))

        {

            TempData["Error"] = "IP обязателен";

            SetAudit("ADD_IP_FAILED", "empty ip");

            return RedirectToAction(nameof(IpAccess));

        }


        if (await _db.IpAccesses.AnyAsync(x => x.IpAddress == ip))

        {

            TempData["Error"] = $"IP {ip} уже есть в списке";

            SetAudit("ADD_IP_FAILED", $"ip={ip} already exists");

            return RedirectToAction(nameof(IpAccess));

        }


        _db.IpAccesses.Add(new IpAccess

        {

            IpAddress = ip,

            UserRole = role,

            Device = device ?? "",

            Comment = comment ?? "",

            TtlHours = ttlHours,

            ExpiresAt = ttlHours.HasValue ? DateTimeOffset.UtcNow.AddHours(ttlHours.Value) : null

        });

        await _db.SaveChangesAsync();


        SetAudit("ADD_IP", $"ip={ip}, role={role}, ttl={ttlHours}");

        TempData["Ok"] = $"IP {ip} добавлен";

        return RedirectToAction(nameof(IpAccess));

    }


    [HttpPost("IpAccess/Remove")]

    public async Task<IActionResult> RemoveIp(int id)

    {

        if (CheckAdmin() is { } r) return r;

        var rule = await _db.IpAccesses.FindAsync(id);

        if (rule != null)

        {

            var ip = rule.IpAddress;

            _db.IpAccesses.Remove(rule);

            await _db.SaveChangesAsync();

            SetAudit("REMOVE_IP", $"id={id}, ip={ip}");

            TempData["Ok"] = "Правило удалено";

        }

        return RedirectToAction(nameof(IpAccess));

    }


    [HttpGet("Audit")]

    public async Task<IActionResult> Audit(

        string? ipFilter,

        string? actionFilter,

        DateTime? dateFrom,

        DateTime? dateTo,

        int page = 1)

    {

        if (CheckAdmin() is { } r) return r;


        const int pageSize = 50;

        if (page < 1) page = 1;


        var query = _db.AuditLogs.AsQueryable();


        if (!string.IsNullOrEmpty(ipFilter))

            query = query.Where(x => x.IpAddress.Contains(ipFilter));

        if (!string.IsNullOrEmpty(actionFilter))

            query = query.Where(x => x.Action.Contains(actionFilter));

        if (dateFrom.HasValue)

            query = query.Where(x => x.CreatedAt >= dateFrom.Value);

        if (dateTo.HasValue)

            query = query.Where(x => x.CreatedAt <= dateTo.Value.AddDays(1));


        var total = await query.CountAsync();

        var totalPages = (int)Math.Ceiling(total / (double)pageSize);

        if (page > totalPages && totalPages > 0) page = totalPages;


        var logs = await query

            .OrderByDescending(x => x.CreatedAt)

            .ThenByDescending(x => x.Id)

            .Skip((page - 1) * pageSize)

            .Take(pageSize)

            .ToListAsync();


        ViewBag.IpFilter = ipFilter;

        ViewBag.ActionFilter = actionFilter;

        ViewBag.DateFrom = dateFrom;

        ViewBag.DateTo = dateTo;

        ViewBag.Page = page;

        ViewBag.TotalPages = totalPages;

        ViewBag.TotalCount = total;


        return View(logs);

    }


    [HttpGet("Import")]

    public async Task<IActionResult> Import()

    {

        if (CheckAdmin() is { } r) return r;

        var runs = await _db.ImportRuns.OrderByDescending(x => x.StartedAt).Take(20).ToListAsync();

        return View(runs);

    }


    [HttpPost("Import/Upload")]

    public async Task<IActionResult> Upload(

        IFormFile file,

        [FromServices] DoctorService doctorService,

        [FromServices] SlotService slotService,

        [FromServices] AppointmentService appointmentService,

        [FromServices] IpAccessService ipAccessService)

    {

        if (CheckAdmin() is { } r) return r;


        if (file == null || file.Length == 0)

        {

            TempData["Error"] = "Файл не выбран";

            return RedirectToAction(nameof(Import));

        }


        string tempPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}_{file.FileName}");

        await using (var stream = new FileStream(tempPath, FileMode.Create))

        {

            await file.CopyToAsync(stream);

        }


        try

        {

            SetAudit("IMPORT_EXCEL", $"file={file.FileName}");


            var doctorResult = await doctorService.ImportAsync(tempPath);

            var slotResult = await slotService.ImportAsync(tempPath);

            var appointmentResult = await appointmentService.ImportAsync(tempPath);

            var ipResult = await ipAccessService.ImportAsync(tempPath);


            var totalErrors = doctorResult.Errors.Count

                            + slotResult.Errors.Count

                            + appointmentResult.Errors.Count

                            + ipResult.Errors.Count;


            TempData["Ok"] = $"Импорт завершён. Врачи: {doctorResult.Saved}, слоты: {slotResult.Saved}, записи: {appointmentResult.Saved}, IP: {ipResult.Saved}. Ошибок: {totalErrors}";

        }

        catch (Exception ex)

        {

            TempData["Error"] = $"Ошибка импорта: {ex.Message}";

        }

        finally

        {

            if (System.IO.File.Exists(tempPath))

                System.IO.File.Delete(tempPath);

        }


        return RedirectToAction(nameof(Import));

    }


    [HttpGet("ImportReport")]

    public async Task<IActionResult> ImportReport(Guid id)

    {

        if (CheckAdmin() is { } r) return r;


        var run = await _db.ImportRuns.FirstOrDefaultAsync(r => r.Id == id);

        if (run == null) return NotFound();


        var errors = await _db.ImportErrors

            .Where(e => e.ImportRunId == id)

            .OrderBy(e => e.ErrorType)

            .ThenBy(e => e.RowNumber)

            .ToListAsync();


        ViewBag.Run = run;

        return View("ImportReport", errors);

    }


    private static DayOfWeek[] ParseOfficeDays(string? raw)

    {

        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<DayOfWeek>();


        var parts = raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);

        var list = new List<DayOfWeek>();

        foreach (var p in parts)

        {

            if (int.TryParse(p.Trim(), out var d) && d >= 1 && d <= 7)

            {

                list.Add((DayOfWeek)(d == 7 ? 0 : d));

            }

        }

        return list.Distinct().OrderBy(x => x).ToArray();

    }

}
