using System.Net;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebApplication1.Controllers;
using WebApplication1.Data;
using WebApplication1.Middleware;
using WebApplication1.Models;
using WebApplication1.Services;
using Xunit;

namespace WebApplication1.Tests;

public class ClinicTests : IDisposable
{
    private sealed class TestDbContext(DbContextOptions<ApplicationDbContext> options)
        : ApplicationDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            // InMemory хранит дни недели без преобразования в массив PostgreSQL integer[].
            modelBuilder.Entity<Doctor>().Property(d => d.OfficeDays)
                .HasConversion((Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter?)null);
        }
    }

    private readonly TestDbContext db = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xlsx");

    private void WriteSheet(string name, params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        workbook.AddWorksheet(name).Cell("B5").InsertData(rows);
        workbook.SaveAs(file);
    }

    [Fact]
    public async Task Doctors_InvalidDays_ReportRowAndSaveNextDoctor()
    {
        WriteSheet("Врачи",
            ["В-1", "Ким О. В.", "Кардиолог", "305", "Пт-Пн"],
            ["В-2", "Соколова А. Н.", "Терапевт", "201", "Пн–Ср, Пт"]);

        var result = await new DoctorService(db).ImportAsync(file);

        Assert.Equal(1, result.Saved);
        var doctor = Assert.Single(db.Doctors);
        Assert.Equal("В-2", doctor.Id);
        Assert.Equal(new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Friday },
            doctor.OfficeDays);
        var error = Assert.Single(db.ImportErrors);
        Assert.Equal("INVALID_OFFICE_DAYS", error.ErrorCode);
        Assert.Equal(5, error.RowNumber);
        Assert.Equal(Assert.Single(db.ImportRuns).Id, error.ImportRunId);
    }

    [Fact]
    public async Task Doctors_RepeatedImport_DoesNotCreateDuplicate()
    {
        WriteSheet("Врачи", new[] { "В-1", "Ким О. В.", "Кардиолог", "305", "Пн" });
        var service = new DoctorService(db);
        Assert.Equal(1, (await service.ImportAsync(file)).Saved);

        var repeat = await service.ImportAsync(file);

        Assert.Equal(0, repeat.Saved);
        Assert.Single(db.Doctors);
        Assert.Equal("EXISTING_ID", Assert.Single(db.ImportErrors).ErrorCode);
    }

    [Fact]
    public async Task Slots_RejectOverlapButAllowAdjacentTime()
    {
        db.Doctors.Add(new Doctor { Id = "В-1" });
        await db.SaveChangesAsync();
        WriteSheet("Слоты",
            ["С-1", "В-1", "2030-01-07", "09:00", "09:30", "1", "Открыт"],
            ["С-2", "В-1", "2030-01-07", "09:15", "09:45", "1", "Открыт"],
            ["С-3", "В-1", "2030-01-07", "09:30", "10:00", "1", "Открыт"]);

        var result = await new SlotService(db).ImportAsync(file);

        Assert.Equal(2, result.Saved);
        Assert.Equal(new[] { "С-1", "С-3" }, db.Slots.OrderBy(s => s.Id).Select(s => s.Id).ToArray());
        var error = Assert.Single(db.ImportErrors);
        Assert.Equal("OVERLAP_FILE", error.ErrorCode);
        Assert.Equal(6, error.RowNumber);
    }

    [Fact]
    public async Task Booking_OnlyShowsFreeSlotsAfterCancellation()
    {
        var tomorrow = DateOnly.FromDateTime(DateTime.Today.AddDays(1));
        db.Doctors.Add(new Doctor { Id = "В-1" });
        db.Slots.AddRange(
            new Slot { Id = "С-1", DoctorId = "В-1", Date = tomorrow, Capacity = 1, IsOpen = true },
            new Slot { Id = "С-2", DoctorId = "В-1", Date = tomorrow, Capacity = 1, IsOpen = true },
            new Slot { Id = "С-3", DoctorId = "В-1", Date = tomorrow, Capacity = 1, IsOpen = false });
        db.Appointments.AddRange(
            new Appointment { SlotId = "С-1", Status = AppointmentStatus.Active },
            new Appointment { SlotId = "С-2", Status = AppointmentStatus.Cancelled });
        await db.SaveChangesAsync();

        var view = Assert.IsType<ViewResult>(await new BookingController(db).Slots("В-1"));

        var slots = Assert.IsAssignableFrom<IEnumerable<Slot>>(view.Model);
        Assert.Equal("С-2", Assert.Single(slots).Id);
    }

    [Fact]
    public async Task Slots_UnknownDoctor_RejectsSlotAndReportsRow()
    {
        WriteSheet("Слоты", new[] { "С-1", "В-99", "2030-01-07", "09:00", "09:30", "1", "Открыт" });

        var result = await new SlotService(db).ImportAsync(file);

        Assert.Equal(0, result.Saved);
        Assert.Empty(db.Slots);
        var error = Assert.Single(db.ImportErrors);
        Assert.Equal("UNKNOWN_DOCTOR", error.ErrorCode);
        Assert.Equal("С-1", error.RecordId);
        Assert.Equal(5, error.RowNumber);
    }

    [Fact]
    public async Task Slots_OverlapWithSavedSlot_RejectsNewInterval()
    {
        db.Doctors.Add(new Doctor { Id = "В-1" });
        db.Slots.Add(new Slot
        {
            Id = "С-1", DoctorId = "В-1", Date = new DateOnly(2030, 1, 7),
            StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(9, 30),
            IsOpen = true, Capacity = 1
        });
        await db.SaveChangesAsync();
        WriteSheet("Слоты", new[] { "С-2", "В-1", "2030-01-07", "09:15", "09:45", "1", "Открыт" });

        var result = await new SlotService(db).ImportAsync(file);

        Assert.Equal(0, result.Saved);
        Assert.Equal("С-1", Assert.Single(db.Slots).Id);
        var error = Assert.Single(db.ImportErrors);
        Assert.Equal("OVERLAP_DB", error.ErrorCode);
        Assert.Equal("С-2", error.RecordId);
    }

    [Fact]
    public async Task IpRole_ForbiddenAddress_Returns403AndStopsRequest()
    {
        db.IpAccesses.Add(new IpAccess { IpAddress = "192.0.2.10", UserRole = Role.Forbidden });
        await db.SaveChangesAsync();
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.10");
        var middleware = new IpRoleMiddleware(_ =>
            throw new InvalidOperationException("Запрещённый запрос прошёл дальше."));

        await middleware.InvokeAsync(context, db);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task IpRole_AdminAccessExpires_NextRequestUsesClientRole()
    {
        var rule = new IpAccess
        {
            IpAddress = "192.0.2.11", UserRole = Role.Administrator,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        db.IpAccesses.Add(rule);
        await db.SaveChangesAsync();
        var roles = new List<Role>();
        var middleware = new IpRoleMiddleware(context =>
        {
            roles.Add(Assert.IsType<Role>(context.Items["UserRole"]));
            return Task.CompletedTask;
        });

        async Task SendRequest()
        {
            var context = new DefaultHttpContext();
            context.Connection.RemoteIpAddress = IPAddress.Parse(rule.IpAddress);
            await middleware.InvokeAsync(context, db);
        }

        await SendRequest();
        rule.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        await SendRequest();

        Assert.Equal(new[] { Role.Administrator, Role.Client }, roles);
    }

    public void Dispose()
    {
        db.Dispose();
        File.Delete(file);
    }
}
