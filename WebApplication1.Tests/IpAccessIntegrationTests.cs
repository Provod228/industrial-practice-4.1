using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Testcontainers.PostgreSql;
using WebApplication1.Data;
using WebApplication1.Services;
using Xunit;

namespace WebApplication1.Tests;

public class IpAccessIntegrationTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task IpAccess_RejectsZeroTtlAndSetsExpirationForValidRule()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var db = new ApplicationDbContext(options);
        await db.Database.MigrateAsync();

        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xlsx");
        try
        {
            using var workbook = new XLWorkbook();
            string[][] rows =
            [
                ["192.168.1.10", "Администратор", "ПК", "", "0"],
                ["192.168.1.11", "Клиент", "Телефон", "", "2"]
            ];
            workbook.AddWorksheet("IP-доступ").Cell("B5").InsertData(rows);
            workbook.SaveAs(file);

            var result = await new IpAccessService(db).ImportAsync(file);

            Assert.Equal(1, result.Saved);
            db.ChangeTracker.Clear();
            var rule = await db.IpAccesses.SingleAsync();
            var run = await db.ImportRuns.SingleAsync();
            Assert.Equal("192.168.1.11", rule.IpAddress);
            Assert.Equal(run.StartedAt.AddHours(2), rule.ExpiresAt);
            var error = await db.ImportErrors.SingleAsync();
            Assert.Equal("INVALID_TTL", error.ErrorCode);
            Assert.Equal(5, error.RowNumber);
            Assert.Equal(run.Id, error.ImportRunId);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
