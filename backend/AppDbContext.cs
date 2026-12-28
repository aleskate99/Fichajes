using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Worksite> Worksites => Set<Worksite>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<AttendanceChangeRequest> AttendanceChangeRequests => Set<AttendanceChangeRequest>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Worksite>(entity =>
        {
            entity.Property(worksite => worksite.Name).HasMaxLength(120).IsRequired();
            entity.Property(worksite => worksite.Location).HasMaxLength(240);
            entity.HasIndex(worksite => worksite.Name).IsUnique();
        });

        builder.Entity<AttendanceRecord>(entity =>
        {
            entity.Property(record => record.EmployeeName).HasMaxLength(160).IsRequired();
            entity.HasOne(record => record.Employee)
                .WithMany()
                .HasForeignKey(record => record.EmployeeId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(record => record.Worksite)
                .WithMany()
                .HasForeignKey(record => record.WorksiteId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(record => new { record.EmployeeId, record.ClockIn });
            entity.HasIndex(record => record.EmployeeId)
                .IsUnique()
                .HasFilter("\"ClockOut\" IS NULL");
            entity.Property(record => record.ClockIn)
                .HasConversion(value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
            entity.Property(record => record.ClockOut)
                .HasConversion(value => value, value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
            entity.Property(record => record.BreakStartedAt)
                .HasConversion(value => value, value => value == null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc));
        });

        builder.Entity<AttendanceChangeRequest>(entity =>
        {
            entity.Property(request => request.EmployeeId).HasMaxLength(450).IsRequired();
            entity.Property(request => request.EmployeeName).HasMaxLength(160).IsRequired();
            entity.Property(request => request.AttendanceRecordId).HasMaxLength(36);
            entity.Property(request => request.OriginalWorksiteName).HasMaxLength(120);
            entity.Property(request => request.WorksiteName).HasMaxLength(120).IsRequired();
            entity.Property(request => request.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(request => request.Status).HasMaxLength(20).IsRequired();
            entity.Property(request => request.ReviewedByUserId).HasMaxLength(450);
            entity.Property(request => request.ReviewedByName).HasMaxLength(160);
            entity.Property(request => request.ReviewNote).HasMaxLength(1000);
            entity.HasIndex(request => new { request.Status, request.SubmittedAtUtc });
            entity.HasIndex(request => new { request.EmployeeId, request.SubmittedAtUtc });
        });
    }
}

public sealed class AttendanceChangeRequest
{
    public required string Id { get; set; }
    public required string EmployeeId { get; set; }
    public required string EmployeeName { get; set; }
    public string? AttendanceRecordId { get; set; }
    public DateTime? OriginalClockIn { get; set; }
    public DateTime? OriginalClockOut { get; set; }
    public int? OriginalWorksiteId { get; set; }
    public string? OriginalWorksiteName { get; set; }
    public int WorksiteId { get; set; }
    public required string WorksiteName { get; set; }
    public DateTime ClockIn { get; set; }
    public DateTime ClockOut { get; set; }
    public required string Reason { get; set; }
    public string Status { get; set; } = "Pendiente";
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAtUtc { get; set; }
    public string? ReviewedByUserId { get; set; }
    public string? ReviewedByName { get; set; }
    public string? ReviewNote { get; set; }
}

public sealed class Worksite
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Location { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AttendanceRecord
{
    public Guid Id { get; set; }
    public required string EmployeeId { get; set; }
    public required string EmployeeName { get; set; }
    public ApplicationUser? Employee { get; set; }
    public int WorksiteId { get; set; }
    public Worksite? Worksite { get; set; }
    public DateTime ClockIn { get; set; }
    public DateTime? ClockOut { get; set; }
    public DateTime? BreakStartedAt { get; set; }
    public long BreakDurationSeconds { get; set; }
}
