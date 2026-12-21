using Microsoft.EntityFrameworkCore;
using WebApplication1.Models;

namespace WebApplication1.Data;

public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Slot> Slots => Set<Slot>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<IpAccess> IpAccesses => Set<IpAccess>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ImportRun> ImportRuns => Set<ImportRun>();
    public DbSet<ImportError> ImportErrors => Set<ImportError>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Конвертация DayOfWeek[] <-> int[] для PostgreSQL
        modelBuilder.Entity<Doctor>()
            .Property(e => e.OfficeDays)
            .HasConversion(
                v => v.Select(x => (int)x).ToArray(),
                v => v.Select(x => (DayOfWeek)x).ToArray()
            )
            .HasColumnType("integer[]");
    }
}