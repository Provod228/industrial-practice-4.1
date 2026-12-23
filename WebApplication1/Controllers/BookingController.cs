using Microsoft.AspNetCore.Mvc;

using Microsoft.EntityFrameworkCore;

using WebApplication1.Data;

using WebApplication1.Models;


namespace WebApplication1.Controllers;


public class BookingController : Controller

{

    private readonly ApplicationDbContext _db;


    public BookingController(ApplicationDbContext db) => _db = db;


    private void SetAudit(string action, string? details = null)

    {

        HttpContext.Items["AuditAction"] = action;

        if (details != null) HttpContext.Items["AuditDetails"] = details;

    }


    [HttpGet]

    public async Task<IActionResult> Index()

    {

        var specialities = await _db.Doctors

            .Select(d => d.Speciality)

            .Distinct()

            .OrderBy(s => s)

            .ToListAsync();


        return View(specialities);

    }


    [HttpGet]

    public async Task<IActionResult> Doctors(string speciality)

    {

        if (string.IsNullOrWhiteSpace(speciality))

            return RedirectToAction(nameof(Index));


        var doctors = await _db.Doctors

            .Where(d => d.Speciality == speciality)

            .OrderBy(d => d.FullName)

            .ToListAsync();


        ViewBag.Speciality = speciality;

        return View(doctors);

    }


    [HttpGet]

    public async Task<IActionResult> Slots(string doctorId)

    {

        var doctor = await _db.Doctors.FindAsync(doctorId);

        if (doctor == null) return NotFound();


        var today = DateOnly.FromDateTime(DateTime.Today);


        var slots = await _db.Slots

            .Where(s => s.DoctorId == doctorId && s.IsOpen && s.Date >= today)

            .OrderBy(s => s.Date).ThenBy(s => s.StartTime)

            .ToListAsync();


        var slotIds = slots.Select(s => s.Id).ToList();

        var counts = await _db.Appointments

            .Where(a => slotIds.Contains(a.SlotId) && a.Status == AppointmentStatus.Active)

            .GroupBy(a => a.SlotId)

            .Select(g => new { SlotId = g.Key, Cnt = g.Count() })

            .ToListAsync();


        var free = slots

            .Where(s =>

            {

                var used = counts.FirstOrDefault(c => c.SlotId == s.Id)?.Cnt ?? 0;

                return used < s.Capacity;

            })

            .ToList();


        ViewBag.Doctor = doctor;

        return View(free);

    }


    [HttpGet]

    public async Task<IActionResult> Create(string slotId)

    {

        var slot = await _db.Slots.Include(s => s.Doctor).FirstOrDefaultAsync(s => s.Id == slotId);

        if (slot == null || !slot.IsOpen) return NotFound();


        ViewBag.Slot = slot;

        return View();

    }


    [HttpPost]

    [ValidateAntiForgeryToken]

    public async Task<IActionResult> Create(string slotId, string patient, string phoneNumber)

    {

        if (string.IsNullOrWhiteSpace(patient) || string.IsNullOrWhiteSpace(phoneNumber))

        {

            TempData["Error"] = "ФИО и телефон обязательны";

            SetAudit("CREATE_APPOINTMENT_FAILED", $"slot={slotId} empty fields");

            return RedirectToAction(nameof(Create), new { slotId });

        }


        await using var tx = await _db.Database.BeginTransactionAsync();


        var slot = await _db.Slots

            .FromSqlRaw("SELECT * FROM \"Slots\" WHERE \"Id\" = {0} FOR UPDATE", slotId)

            .FirstOrDefaultAsync();


        if (slot == null || !slot.IsOpen)

        {

            TempData["Error"] = "Слот недоступен";

            SetAudit("CREATE_APPOINTMENT_FAILED", $"slot={slotId} unavailable");

            return RedirectToAction(nameof(Index));

        }


        var used = await _db.Appointments

            .CountAsync(a => a.SlotId == slotId && a.Status == AppointmentStatus.Active);


        if (used >= slot.Capacity)

        {

            TempData["Error"] = "Слот уже занят";

            SetAudit("CREATE_APPOINTMENT_FAILED", $"slot={slotId} capacity full");

            return RedirectToAction(nameof(Slots), new { doctorId = slot.DoctorId });

        }


        var apt = new Appointment

        {

            SlotId = slotId,

            Patient = patient.Trim(),

            PhoneNumber = phoneNumber.Trim(),

            AppointmentDate = DateTime.UtcNow,

            Status = AppointmentStatus.Active

        };


        _db.Appointments.Add(apt);

        await _db.SaveChangesAsync();

        await tx.CommitAsync();


        SetAudit("CREATE_APPOINTMENT", $"slot={slotId}, patient={patient}, phone={phoneNumber}");

        TempData["Ok"] = $"Вы записаны: {patient}, слот {slotId}";

        return RedirectToAction(nameof(My), new { phone = phoneNumber.Trim() });

    }


    [HttpGet]

    public async Task<IActionResult> My(string phone)

    {

        if (string.IsNullOrWhiteSpace(phone))

            return View(new List<Appointment>());


        var list = await _db.Appointments

            .Include(a => a.Slot)!.ThenInclude(s => s!.Doctor)

            .Where(a => a.PhoneNumber == phone.Trim())

            .OrderByDescending(a => a.AppointmentDate)

            .ToListAsync();


        ViewBag.Phone = phone;

        return View(list);

    }

}
