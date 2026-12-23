using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using WebApplication1.Data;
using WebApplication1.Models;
using WebApplication1.Services;
using Xunit;

namespace WebApplication1.Tests;

public class AppointmentIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task ConcurrentImports_OneFreePlace_SavesOneAppointmentAndReportsConflict()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(postgres.GetConnectionString()).Options;

        await using (var setup = new ApplicationDbContext(options))
        {
            await setup.Database.MigrateAsync();
            setup.Doctors.Add(new Doctor { Id = "В-1" });
            setup.Slots.Add(new Slot
            {
                Id = "С-112", DoctorId = "В-1", Date = new DateOnly(2030, 1, 7),
                StartTime = new TimeOnly(10, 0), EndTime = new TimeOnly(10, 30),
                Capacity = 1, IsOpen = true
            });
            await setup.SaveChangesAsync();
        }

        var first = CreateWorkbook(319);
        try
        {
            var second = CreateWorkbook(320);
            try
            {
                // У каждого импорта отдельное подключение и свой контекст EF.
                await using var db1 = new ApplicationDbContext(options);
                await using var db2 = new ApplicationDbContext(options);
                var results = await Task.WhenAll(
                    Task.Run(() => new AppointmentService(db1).ImportAsync(first)),
                    Task.Run(() => new AppointmentService(db2).ImportAsync(second)));

                Assert.Equal(1, results.Sum(r => r.Saved));
                Assert.Equal(1, results.Sum(r => r.Errors.Count));
            }
            finally
            {
                File.Delete(second);
            }
        }
        finally
        {
            File.Delete(first);
        }

        await using var check = new ApplicationDbContext(options);
        var saved = await check.Appointments.SingleAsync();
        Assert.Equal("С-112", saved.SlotId);
        Assert.Equal(AppointmentStatus.Active, saved.Status);
        Assert.Contains(saved.Id, new[] { 319, 320 });
        var error = await check.ImportErrors.SingleAsync();
        Assert.Equal(saved.Id == 319 ? "320" : "319", error.RecordId);
        Assert.Equal("CAPACITY_EXCEEDED", error.ErrorCode);
        Assert.Equal("Aggregate", error.ErrorType);
        var runs = await check.ImportRuns.ToListAsync();
        Assert.Equal(2, runs.Count);
        Assert.Contains(runs, r => r.Id == error.ImportRunId && r.FailedRows == 1 && r.AggregateViolations == 1);
        Assert.Contains(runs, r => r.SucceededRows == 1 && r.FailedRows == 0);
    }

    private static string CreateWorkbook(int id)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xlsx");
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Записи");
        string[] row = [id.ToString(), "С-112", $"Пациент {id}", $"+70000000{id}", "2030-01-06", "Активна"];
        sheet.Cell("B5").InsertData(new[] { row });
        workbook.SaveAs(path);
        return path;
    }
}
