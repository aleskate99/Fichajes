using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

public static class DatabaseInitializer
{
    private static readonly string[] Roles = ["Admin", "Trabajador"];

    public static async Task InitializeAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var schemaCreated = await database.Database.EnsureCreatedAsync();
        if (!schemaCreated && database.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            var connection = database.Database.GetDbConnection();
            var closeConnection = connection.State != System.Data.ConnectionState.Open;
            if (closeConnection)
                await connection.OpenAsync();

            bool hasIdentitySchema;
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT to_regclass('public.\"AspNetRoles\"') IS NOT NULL";
                hasIdentitySchema = (bool)(await command.ExecuteScalarAsync())!;
            }
            finally
            {
                if (closeConnection)
                    await connection.CloseAsync();
            }

            if (!hasIdentitySchema)
                await database.Database.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        }

        if (database.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            await database.Database.ExecuteSqlRawAsync(
                "ALTER TABLE \"AspNetUsers\" ADD COLUMN IF NOT EXISTS \"ProfilePhoto\" text NULL;");
            await database.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "AttendanceChangeRequests" (
                    "Id" character varying(36) NOT NULL PRIMARY KEY,
                    "EmployeeId" character varying(450) NOT NULL,
                    "EmployeeName" character varying(160) NOT NULL,
                    "AttendanceRecordId" character varying(36),
                    "OriginalClockIn" timestamp with time zone,
                    "OriginalClockOut" timestamp with time zone,
                    "OriginalWorksiteId" integer,
                    "OriginalWorksiteName" character varying(120),
                    "WorksiteId" integer NOT NULL,
                    "WorksiteName" character varying(120) NOT NULL,
                    "ClockIn" timestamp with time zone NOT NULL,
                    "ClockOut" timestamp with time zone NOT NULL,
                    "Reason" character varying(1000) NOT NULL,
                    "Status" character varying(20) NOT NULL,
                    "SubmittedAtUtc" timestamp with time zone NOT NULL,
                    "ReviewedAtUtc" timestamp with time zone,
                    "ReviewedByUserId" character varying(450),
                    "ReviewedByName" character varying(160),
                    "ReviewNote" character varying(1000)
                );
                CREATE INDEX IF NOT EXISTS "IX_AttendanceChangeRequests_Status_SubmittedAtUtc"
                    ON "AttendanceChangeRequests" ("Status", "SubmittedAtUtc");
                CREATE INDEX IF NOT EXISTS "IX_AttendanceChangeRequests_EmployeeId_SubmittedAtUtc"
                    ON "AttendanceChangeRequests" ("EmployeeId", "SubmittedAtUtc");
                CREATE TABLE IF NOT EXISTS "AttendanceAuditEntries" (
                    "Id" uuid NOT NULL PRIMARY KEY,
                    "AttendanceRecordId" uuid,
                    "EmployeeId" character varying(450) NOT NULL,
                    "EmployeeName" character varying(160) NOT NULL,
                    "ActorUserId" character varying(450) NOT NULL,
                    "ActorName" character varying(160) NOT NULL,
                    "ActorRole" character varying(40) NOT NULL,
                    "Action" character varying(80) NOT NULL,
                    "Details" character varying(3000) NOT NULL,
                    "OccurredAtUtc" timestamp with time zone NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_AttendanceAuditEntries_EmployeeId_OccurredAtUtc"
                    ON "AttendanceAuditEntries" ("EmployeeId", "OccurredAtUtc");
                CREATE INDEX IF NOT EXISTS "IX_AttendanceAuditEntries_AttendanceRecordId_OccurredAtUtc"
                    ON "AttendanceAuditEntries" ("AttendanceRecordId", "OccurredAtUtc");
                """);
        }
        else
        {
            var connection = database.Database.GetDbConnection();
            var closeConnection = connection.State != System.Data.ConnectionState.Open;
            if (closeConnection)
                await connection.OpenAsync();
            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA table_info(\"AspNetUsers\")";
                await using var reader = await command.ExecuteReaderAsync();
                var hasProfilePhoto = false;
                while (await reader.ReadAsync())
                    if (reader.GetString(1) == "ProfilePhoto") hasProfilePhoto = true;
                await reader.DisposeAsync();
                if (!hasProfilePhoto)
                    await database.Database.ExecuteSqlRawAsync(
                        "ALTER TABLE \"AspNetUsers\" ADD COLUMN \"ProfilePhoto\" TEXT NULL;");
            }
            finally
            {
                if (closeConnection)
                    await connection.CloseAsync();
            }
            await database.Database.ExecuteSqlRawAsync("""
                CREATE TABLE IF NOT EXISTS "AttendanceChangeRequests" (
                    "Id" TEXT NOT NULL PRIMARY KEY,
                    "EmployeeId" TEXT NOT NULL,
                    "EmployeeName" TEXT NOT NULL,
                    "AttendanceRecordId" TEXT,
                    "OriginalClockIn" TEXT,
                    "OriginalClockOut" TEXT,
                    "OriginalWorksiteId" INTEGER,
                    "OriginalWorksiteName" TEXT,
                    "WorksiteId" INTEGER NOT NULL,
                    "WorksiteName" TEXT NOT NULL,
                    "ClockIn" TEXT NOT NULL,
                    "ClockOut" TEXT NOT NULL,
                    "Reason" TEXT NOT NULL,
                    "Status" TEXT NOT NULL,
                    "SubmittedAtUtc" TEXT NOT NULL,
                    "ReviewedAtUtc" TEXT,
                    "ReviewedByUserId" TEXT,
                    "ReviewedByName" TEXT,
                    "ReviewNote" TEXT
                );
                CREATE INDEX IF NOT EXISTS "IX_AttendanceChangeRequests_Status_SubmittedAtUtc"
                    ON "AttendanceChangeRequests" ("Status", "SubmittedAtUtc");
                CREATE INDEX IF NOT EXISTS "IX_AttendanceChangeRequests_EmployeeId_SubmittedAtUtc"
                    ON "AttendanceChangeRequests" ("EmployeeId", "SubmittedAtUtc");
                CREATE TABLE IF NOT EXISTS "AttendanceAuditEntries" (
                    "Id" TEXT NOT NULL PRIMARY KEY,
                    "AttendanceRecordId" TEXT,
                    "EmployeeId" TEXT NOT NULL,
                    "EmployeeName" TEXT NOT NULL,
                    "ActorUserId" TEXT NOT NULL,
                    "ActorName" TEXT NOT NULL,
                    "ActorRole" TEXT NOT NULL,
                    "Action" TEXT NOT NULL,
                    "Details" TEXT NOT NULL,
                    "OccurredAtUtc" TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS "IX_AttendanceAuditEntries_EmployeeId_OccurredAtUtc"
                    ON "AttendanceAuditEntries" ("EmployeeId", "OccurredAtUtc");
                CREATE INDEX IF NOT EXISTS "IX_AttendanceAuditEntries_AttendanceRecordId_OccurredAtUtc"
                    ON "AttendanceAuditEntries" ("AttendanceRecordId", "OccurredAtUtc");
                """);
        }

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
        {
            if (!await roles.RoleExistsAsync(role))
            {
                var result = await roles.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                    throw new InvalidOperationException($"No se pudo crear el rol {role}: {string.Join(", ", result.Errors.Select(error => error.Description))}");
            }
        }

        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var email = configuration["INITIAL_ADMIN_EMAIL"]?.Trim();
        var password = configuration["INITIAL_ADMIN_PASSWORD"];
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(password))
        {
            app.Logger.LogWarning("No se ha configurado INITIAL_ADMIN_EMAIL/INITIAL_ADMIN_PASSWORD; no se ha creado una cuenta administradora.");
            return;
        }

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Configura INITIAL_ADMIN_EMAIL e INITIAL_ADMIN_PASSWORD juntos.");

        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = configuration["INITIAL_ADMIN_NAME"]?.Trim() is { Length: > 0 } name ? name : "Administrador",
                IsActive = true,
                LockoutEnabled = true
            };

            var createResult = await users.CreateAsync(user, password);
            if (!createResult.Succeeded)
                throw new InvalidOperationException($"No se pudo crear el administrador inicial: {string.Join(", ", createResult.Errors.Select(error => error.Description))}");
        }

        if (!await users.IsInRoleAsync(user, "Admin"))
        {
            var roleResult = await users.AddToRoleAsync(user, "Admin");
            if (!roleResult.Succeeded)
                throw new InvalidOperationException($"No se pudo asignar el rol Admin: {string.Join(", ", roleResult.Errors.Select(error => error.Description))}");
        }
    }
}
