using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var localFrontendPath = Path.GetFullPath(Path.Combine(
    AppContext.BaseDirectory,
    "..",
    "..",
    "..",
    "..",
    "frontend",
    "dist",
    "fichappjes",
    "browser"));
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = Directory.Exists(localFrontendPath) ? localFrontendPath : null
});
builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var serveFrontend = Directory.Exists(builder.Environment.WebRootPath);

var databaseProvider = builder.Configuration["DATABASE_PROVIDER"]?.Trim().ToLowerInvariant() ?? "sqlite";
if (databaseProvider == "postgres")
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("Configura ConnectionStrings__DefaultConnection para PostgreSQL.");

    builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(
        connectionString,
        postgres => postgres.EnableRetryOnFailure()));
}
else if (databaseProvider == "sqlite")
{
    var configuredPath = builder.Configuration["SQLITE_DATABASE_PATH"];
    var databasePath = string.IsNullOrWhiteSpace(configuredPath)
        ? Path.Combine(builder.Environment.ContentRootPath, "data", "fichappjes.db")
        : Path.GetFullPath(configuredPath);
    var dataDirectory = Path.GetDirectoryName(databasePath)!;
    Directory.CreateDirectory(dataDirectory);
    builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite($"Data Source={databasePath}"));
}
else
{
    throw new InvalidOperationException("DATABASE_PROVIDER solo puede ser 'sqlite' o 'postgres'.");
}

var signingKey = builder.Configuration["AUTH_SIGNING_KEY"];
if (string.IsNullOrWhiteSpace(signingKey))
{
    if (!builder.Environment.IsDevelopment())
        throw new InvalidOperationException("Configura AUTH_SIGNING_KEY en el entorno de producción.");

    signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
}

if (Encoding.UTF8.GetByteCount(signingKey) < 32)
    throw new InvalidOperationException("AUTH_SIGNING_KEY debe tener al menos 32 bytes.");

builder.Services.AddSingleton(new TokenService(signingKey));
builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 10;
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = TokenService.Issuer,
            ValidateAudience = true,
            ValidAudience = TokenService.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization();

var allowedOrigins = builder.Configuration["CORS_ORIGINS"]?
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    ?? ["http://localhost:4200"];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
if (serveFrontend)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

await DatabaseInitializer.InitializeAsync(app);

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

var auth = app.MapGroup("/api/auth");
auth.MapPost("/login", async (
    LoginRequest request,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signInManager,
    TokenService tokens) =>
{
    var email = request.Email?.Trim();
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(request.Password))
        return Results.BadRequest(new { message = "Introduce correo y contraseña." });

    var user = await users.FindByEmailAsync(email);
    if (user is null || !user.IsActive)
        return Results.Unauthorized();

    var passwordValid = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
    if (!passwordValid.Succeeded)
        return Results.Unauthorized();

    var roles = await users.GetRolesAsync(user);
    var token = tokens.CreateToken(user, roles);
    return Results.Ok(new
    {
        accessToken = token,
        expiresAtUtc = DateTime.UtcNow.Add(TokenService.Lifetime),
        user = new { id = user.Id, name = user.FullName, email = user.Email, roles }
    });
});

auth.MapPost("/forgot-password", async (
    ForgotPasswordRequest request,
    UserManager<ApplicationUser> users,
    IEmailSender emailSender,
    IConfiguration configuration,
    ILoggerFactory loggerFactory) =>
{
    var accepted = Results.Ok(new
    {
        message = "Si existe una cuenta activa con ese correo, recibirás un enlace para restablecer la contraseña."
    });

    if (!emailSender.IsConfigured)
        return Results.Problem("El restablecimiento por correo todavía no está configurado.", statusCode: StatusCodes.Status503ServiceUnavailable);

    var email = request.Email?.Trim();
    if (string.IsNullOrWhiteSpace(email)) return accepted;

    var user = await users.FindByEmailAsync(email);
    if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(user.Email)) return accepted;

    var token = await users.GeneratePasswordResetTokenAsync(user);
    var fallbackPublicUrl = app.Environment.IsDevelopment()
        ? "http://127.0.0.1:4200"
        : "https://fichappjes-reco-duero-931v.onrender.com";
    var publicUrl = (configuration["APP_PUBLIC_URL"] ?? fallbackPublicUrl).TrimEnd('/');
    var resetUrl = $"{publicUrl}/reset-password?email={Uri.EscapeDataString(user.Email)}&token={Uri.EscapeDataString(token)}";
    try
    {
        await emailSender.SendPasswordResetAsync(user.Email, resetUrl, CancellationToken.None);
    }
    catch (Exception exception)
    {
        loggerFactory.CreateLogger("PasswordReset").LogError(exception, "No se pudo enviar un correo de restablecimiento.");
    }

    return accepted;
});

auth.MapPost("/reset-password", async (
    ResetPasswordRequest request,
    UserManager<ApplicationUser> users) =>
{
    if (string.IsNullOrWhiteSpace(request.Email)
        || string.IsNullOrWhiteSpace(request.Token)
        || string.IsNullOrWhiteSpace(request.NewPassword))
        return Results.BadRequest(new { message = "El enlace no es válido o ha caducado. Solicita uno nuevo." });

    var user = await users.FindByEmailAsync(request.Email.Trim());
    if (user is null || !user.IsActive)
        return Results.BadRequest(new { message = "El enlace no es válido o ha caducado. Solicita uno nuevo." });

    var result = await users.ResetPasswordAsync(user, request.Token, request.NewPassword);
    if (!result.Succeeded)
        return Results.BadRequest(new { message = "No se pudo restablecer la contraseña. Comprueba los requisitos o solicita un enlace nuevo." });

    return Results.Ok(new { message = "Contraseña restablecida. Ya puedes iniciar sesión." });
});

auth.MapGet("/me", (ClaimsPrincipal principal) => Results.Ok(new
{
    id = principal.FindFirstValue("sub"),
    name = principal.FindFirstValue("name"),
    email = principal.FindFirstValue("email"),
    roles = principal.FindAll("role").Select(claim => claim.Value).ToArray()
})).RequireAuthorization();

auth.MapPost("/change-password", async (
    ChangePasswordRequest request,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users) =>
{
    var userId = principal.FindFirstValue("sub");
    if (userId is null) return Results.Unauthorized();

    var user = await users.FindByIdAsync(userId);
    if (user is null || !user.IsActive) return Results.Unauthorized();

    var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
    if (!result.Succeeded)
        return Results.BadRequest(new { message = "No se pudo cambiar la contraseña. Comprueba la actual y que la nueva cumpla los requisitos." });

    return Results.NoContent();
}).RequireAuthorization();

auth.MapPut("/profile", async (
    ProfileUpdateRequest request,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users,
    TokenService tokens) =>
{
    var userId = principal.FindFirstValue("sub");
    if (userId is null) return Results.Unauthorized();
    var user = await users.FindByIdAsync(userId);
    if (user is null || !user.IsActive) return Results.Unauthorized();

    var fullName = request.FullName?.Trim();
    var email = request.Email?.Trim();
    if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > 160)
        return Results.BadRequest(new { message = "El nombre es obligatorio y no puede superar 160 caracteres." });
    if (string.IsNullOrWhiteSpace(email) || email.Length > 256 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
        return Results.BadRequest(new { message = "Introduce un correo válido de hasta 256 caracteres." });

    var existing = await users.FindByEmailAsync(email);
    if (existing is not null && existing.Id != user.Id)
        return Results.Conflict(new { message = "Ese correo ya está asociado a otra cuenta." });

    user.FullName = fullName;
    user.Email = email;
    user.UserName = email;
    user.NormalizedEmail = users.NormalizeEmail(email);
    user.NormalizedUserName = users.NormalizeName(email);
    var update = await users.UpdateAsync(user);
    if (!update.Succeeded)
        return Results.BadRequest(new { message = "No se pudo actualizar el perfil.", errors = update.Errors.Select(error => error.Description) });

    var roles = await users.GetRolesAsync(user);
    return Results.Ok(new
    {
        accessToken = tokens.CreateToken(user, roles),
        expiresAtUtc = DateTime.UtcNow.Add(TokenService.Lifetime),
        user = new { id = user.Id, name = user.FullName, email = user.Email, roles }
    });
}).RequireAuthorization();

auth.MapGet("/profile-photo", async (
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users) =>
{
    var userId = principal.FindFirstValue("sub");
    if (userId is null) return Results.Unauthorized();
    var user = await users.FindByIdAsync(userId);
    if (user is null || !user.IsActive) return Results.Unauthorized();
    return Results.Ok(new { profilePhoto = user.ProfilePhoto });
}).RequireAuthorization();

auth.MapPut("/profile-photo", async (
    ProfilePhotoUpdateRequest request,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users) =>
{
    var userId = principal.FindFirstValue("sub");
    if (userId is null) return Results.Unauthorized();
    var user = await users.FindByIdAsync(userId);
    if (user is null || !user.IsActive) return Results.Unauthorized();

    const string prefix = "data:image/jpeg;base64,";
    if (request.ProfilePhoto is not null)
    {
        if (!request.ProfilePhoto.StartsWith(prefix, StringComparison.Ordinal))
            return Results.BadRequest(new { message = "La foto debe estar en formato JPEG." });
        try
        {
            var bytes = Convert.FromBase64String(request.ProfilePhoto[prefix.Length..]);
            if (bytes.Length is 0 or > 65_536)
                return Results.BadRequest(new { message = "La foto optimizada no puede superar 64 KB." });
        }
        catch (FormatException)
        {
            return Results.BadRequest(new { message = "La foto no tiene un formato válido." });
        }
    }

    user.ProfilePhoto = request.ProfilePhoto;
    var update = await users.UpdateAsync(user);
    if (!update.Succeeded)
        return Results.BadRequest(new { message = "No se pudo guardar la foto de perfil." });
    return Results.Ok(new { profilePhoto = user.ProfilePhoto });
}).RequireAuthorization();

var worksites = app.MapGroup("/api/worksites").RequireAuthorization();
worksites.MapGet("", async (AppDbContext database) =>
    Results.Ok(await database.Worksites.AsNoTracking()
        .Where(worksite => worksite.IsActive)
        .OrderBy(worksite => worksite.Name)
        .Select(worksite => new WorksiteResponse(worksite.Id, worksite.Name, worksite.Location, worksite.IsActive))
        .ToArrayAsync()));

var admin = app.MapGroup("/api/admin").RequireAuthorization(policy => policy.RequireRole("Admin"));
admin.MapGet("/worksites", async (AppDbContext database) =>
    Results.Ok(await database.Worksites.AsNoTracking()
        .OrderByDescending(worksite => worksite.IsActive)
        .ThenBy(worksite => worksite.Name)
        .Select(worksite => new WorksiteResponse(worksite.Id, worksite.Name, worksite.Location, worksite.IsActive))
        .ToArrayAsync()));

admin.MapPost("/worksites", async (WorksiteRequest request, AppDbContext database) =>
{
    var name = request.Name?.Trim();
    if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
        return Results.BadRequest(new { message = "El nombre de la obra es obligatorio y no puede superar 120 caracteres." });

    if (await database.Worksites.AnyAsync(worksite => worksite.Name.ToLower() == name.ToLower()))
        return Results.Conflict(new { message = "Ya existe una obra con ese nombre." });

    var worksite = new Worksite
    {
        Name = name,
        Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim(),
        IsActive = true
    };
    database.Worksites.Add(worksite);
    await database.SaveChangesAsync();
    return Results.Created($"/api/admin/worksites/{worksite.Id}",
        new WorksiteResponse(worksite.Id, worksite.Name, worksite.Location, worksite.IsActive));
});

admin.MapPut("/worksites/{id:int}", async (int id, WorksiteUpdateRequest request, AppDbContext database) =>
{
    var worksite = await database.Worksites.FindAsync(id);
    if (worksite is null) return Results.NotFound(new { message = "No se encontró la obra." });

    if (request.Name is not null)
    {
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120)
            return Results.BadRequest(new { message = "El nombre no puede estar vacío ni superar 120 caracteres." });
        if (await database.Worksites.AnyAsync(item => item.Id != id && item.Name.ToLower() == name.ToLower()))
            return Results.Conflict(new { message = "Ya existe una obra con ese nombre." });
        worksite.Name = name;
    }

    if (request.Location is not null)
        worksite.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
    if (request.IsActive is { } isActive)
        worksite.IsActive = isActive;

    await database.SaveChangesAsync();
    return Results.Ok(new WorksiteResponse(worksite.Id, worksite.Name, worksite.Location, worksite.IsActive));
});

admin.MapDelete("/worksites/{id:int}", async (int id, AppDbContext database) =>
{
    var worksite = await database.Worksites.FindAsync(id);
    if (worksite is null) return Results.NotFound(new { message = "No se encontró la obra." });
    if (await database.AttendanceRecords.AnyAsync(record => record.WorksiteId == id))
        return Results.Conflict(new { message = "Esta obra ya tiene fichajes asociados y no se puede eliminar. Puedes archivarla para que deje de aparecer en los nuevos fichajes." });

    database.Worksites.Remove(worksite);
    await database.SaveChangesAsync();
    return Results.NoContent();
});

admin.MapGet("/workers", async (UserManager<ApplicationUser> users) =>
{
    var workers = await users.Users.AsNoTracking().OrderBy(user => user.FullName).ToListAsync();
    var response = new List<WorkerResponse>(workers.Count);
    foreach (var worker in workers)
    {
        var roles = await users.GetRolesAsync(worker);
        if (!roles.Contains("Trabajador", StringComparer.Ordinal)) continue;
        response.Add(new WorkerResponse(worker.Id, worker.FullName, worker.Email ?? "", worker.IsActive, roles.ToArray(), worker.ProfilePhoto));
    }
    return Results.Ok(response);
});

admin.MapGet("/attendance", async (
    DateTimeOffset? from,
    DateTimeOffset? to,
    string? workerId,
    int? worksiteId,
    AppDbContext database) =>
{
    if (from is not null && to is not null && from > to)
        return Results.BadRequest(new { message = "La fecha inicial no puede ser posterior a la fecha final." });

    IQueryable<AttendanceRecord> query = database.AttendanceRecords.AsNoTracking()
        .Include(record => record.Worksite);
    if (from is not null)
        query = query.Where(record => record.ClockIn >= from.Value.UtcDateTime);
    if (to is not null)
        query = query.Where(record => record.ClockIn < to.Value.UtcDateTime);
    if (!string.IsNullOrWhiteSpace(workerId))
        query = query.Where(record => record.EmployeeId == workerId);
    if (worksiteId is not null)
        query = query.Where(record => record.WorksiteId == worksiteId.Value);

    var records = await query.OrderByDescending(record => record.ClockIn)
        .Select(record => new AttendanceResponse(
            record.Id,
            record.EmployeeId,
            record.EmployeeName,
            record.Worksite!.Name,
            record.WorksiteId,
            record.ClockIn,
            record.ClockOut,
            record.BreakStartedAt,
            record.BreakDurationSeconds))
        .ToArrayAsync();
    return Results.Ok(records);
});

admin.MapGet("/attendance/current", async (AppDbContext database) =>
{
    var records = await database.AttendanceRecords.AsNoTracking()
        .Include(record => record.Worksite)
        .Where(record => record.ClockOut == null)
        .OrderBy(record => record.ClockIn)
        .Select(record => new AttendanceResponse(
            record.Id,
            record.EmployeeId,
            record.EmployeeName,
            record.Worksite!.Name,
            record.WorksiteId,
            record.ClockIn,
            record.ClockOut,
            record.BreakStartedAt,
            record.BreakDurationSeconds))
        .ToArrayAsync();
    return Results.Ok(records);
});

admin.MapGet("/attendance-audit", async (
    DateTimeOffset? from,
    DateTimeOffset? to,
    string? workerId,
    AppDbContext database) =>
{
    if (from is not null && to is not null && from > to)
        return Results.BadRequest(new { message = "La fecha inicial no puede ser posterior a la fecha final." });

    IQueryable<AttendanceAuditEntry> query = database.AttendanceAuditEntries.AsNoTracking();
    if (from is not null) query = query.Where(entry => entry.OccurredAtUtc >= from.Value.UtcDateTime);
    if (to is not null) query = query.Where(entry => entry.OccurredAtUtc < to.Value.UtcDateTime);
    if (!string.IsNullOrWhiteSpace(workerId)) query = query.Where(entry => entry.EmployeeId == workerId);
    var entries = await query.OrderByDescending(entry => entry.OccurredAtUtc)
        .Take(500)
        .Select(entry => new AttendanceAuditResponse(
            entry.Id,
            entry.AttendanceRecordId,
            entry.EmployeeId,
            entry.EmployeeName,
            entry.ActorName,
            entry.ActorRole,
            entry.Action,
            entry.Details,
            entry.OccurredAtUtc))
        .ToArrayAsync();
    return Results.Ok(entries);
});

admin.MapGet("/attendance-change-requests", async (AppDbContext database) =>
{
    var requests = await database.AttendanceChangeRequests.AsNoTracking()
        .OrderBy(request => request.Status == "Pendiente" ? 0 : 1)
        .ThenByDescending(request => request.SubmittedAtUtc)
        .Take(200)
        .ToListAsync();
    return Results.Ok(requests.Select(ToChangeRequestResponse));
});

admin.MapPost("/attendance-change-requests/{id}/review", async (
    string id,
    AttendanceChangeReviewRequest review,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users,
    AppDbContext database) =>
{
    var change = await database.AttendanceChangeRequests.FirstOrDefaultAsync(item => item.Id == id);
    if (change is null) return Results.NotFound(new { message = "No se encontró la solicitud." });
    if (change.Status != "Pendiente")
        return Results.Conflict(new { message = "Esta solicitud ya fue revisada." });

    var reviewNote = review.Note?.Trim();
    if (reviewNote?.Length > 1000)
        return Results.BadRequest(new { message = "La nota no puede superar 1000 caracteres." });
    if (!review.Approve && string.IsNullOrWhiteSpace(reviewNote))
        return Results.BadRequest(new { message = "Añade un motivo para rechazar la solicitud." });

    Guid? affectedRecordId = Guid.TryParse(change.AttendanceRecordId, out var linkedRecordId)
        ? linkedRecordId
        : null;
    if (review.Approve)
    {
        var targetId = string.IsNullOrWhiteSpace(change.AttendanceRecordId)
            ? (Guid?)null
            : Guid.TryParse(change.AttendanceRecordId, out var parsedId) ? parsedId : null;
        if (!string.IsNullOrWhiteSpace(change.AttendanceRecordId) && targetId is null)
            return Results.Conflict(new { message = "El fichaje asociado no es válido." });

        var target = targetId is null
            ? null
            : await database.AttendanceRecords.FirstOrDefaultAsync(record => record.Id == targetId && record.EmployeeId == change.EmployeeId);
        if (targetId is not null && target is null)
            return Results.Conflict(new { message = "El fichaje original ya no existe." });
        if (target is not null)
        {
            if (target.ClockOut is null)
                return Results.Conflict(new { message = "No se puede corregir una jornada que sigue abierta." });
            if (target.ClockIn != change.OriginalClockIn || target.ClockOut != change.OriginalClockOut
                || target.WorksiteId != change.OriginalWorksiteId)
                return Results.Conflict(new { message = "El fichaje cambió desde que se envió la solicitud. Actualiza la lista antes de revisarla." });
            if (target.BreakDurationSeconds > (long)(change.ClockOut - change.ClockIn).TotalSeconds)
                return Results.Conflict(new { message = "La pausa registrada supera la duración solicitada." });
        }

        if (!await database.Worksites.AnyAsync(worksite => worksite.Id == change.WorksiteId))
            return Results.Conflict(new { message = "La obra asociada ya no existe." });

        var overlaps = await database.AttendanceRecords.AnyAsync(record =>
            record.EmployeeId == change.EmployeeId
            && (targetId == null || record.Id != targetId.Value)
            && record.ClockIn < change.ClockOut
            && (record.ClockOut == null || record.ClockOut > change.ClockIn));
        if (overlaps)
            return Results.Conflict(new { message = "La corrección se solapa con otro fichaje del trabajador." });

        if (target is null)
        {
            var createdRecordId = Guid.NewGuid();
            affectedRecordId = createdRecordId;
            database.AttendanceRecords.Add(new AttendanceRecord
            {
                Id = createdRecordId,
                EmployeeId = change.EmployeeId,
                EmployeeName = change.EmployeeName,
                WorksiteId = change.WorksiteId,
                ClockIn = change.ClockIn,
                ClockOut = change.ClockOut
            });
        }
        else
        {
            affectedRecordId = target.Id;
            target.ClockIn = change.ClockIn;
            target.ClockOut = change.ClockOut;
            target.WorksiteId = change.WorksiteId;
        }
        change.Status = "Aprobada";
    }
    else
    {
        change.Status = "Rechazada";
    }

    var reviewerId = principal.FindFirstValue("sub");
    if (reviewerId is null) return Results.Unauthorized();
    var reviewer = await users.FindByIdAsync(reviewerId);
    change.ReviewedAtUtc = DateTime.UtcNow;
    change.ReviewedByUserId = reviewerId;
    change.ReviewedByName = reviewer?.FullName ?? principal.FindFirstValue("name") ?? "Administración";
    change.ReviewNote = string.IsNullOrWhiteSpace(reviewNote) ? null : reviewNote;
    database.AttendanceAuditEntries.Add(new AttendanceAuditEntry
    {
        AttendanceRecordId = affectedRecordId,
        EmployeeId = change.EmployeeId,
        EmployeeName = change.EmployeeName,
        ActorUserId = reviewerId,
        ActorName = change.ReviewedByName ?? "Administración",
        ActorRole = "Admin",
        Action = review.Approve ? "Corrección aprobada" : "Solicitud rechazada",
        Details = review.Approve
            ? $"{change.OriginalClockIn?.ToString("dd/MM/yyyy HH:mm") ?? "Sin registro"} – {change.OriginalClockOut?.ToString("HH:mm") ?? "sin registro"} → {change.ClockIn:dd/MM/yyyy HH:mm} – {change.ClockOut:HH:mm} · {change.OriginalWorksiteName ?? "Sin obra"} → {change.WorksiteName}. Motivo: {change.Reason}{(string.IsNullOrWhiteSpace(reviewNote) ? "" : $" Nota: {reviewNote}")}"
            : $"Solicitud para {change.ClockIn:dd/MM/yyyy HH:mm} – {change.ClockOut:HH:mm} en {change.WorksiteName}. Motivo del trabajador: {change.Reason}. Rechazo: {reviewNote}",
        OccurredAtUtc = change.ReviewedAtUtc!.Value
    });
    await database.SaveChangesAsync();
    return Results.Ok(ToChangeRequestResponse(change));
});

admin.MapPost("/workers", async (
    WorkerCreateRequest request,
    UserManager<ApplicationUser> users) =>
{
    var email = request.Email?.Trim();
    var fullName = request.FullName?.Trim();
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(fullName))
        return Results.BadRequest(new { message = "Correo y nombre son obligatorios." });
    if (await users.FindByEmailAsync(email) is not null)
        return Results.Conflict(new { message = "Ya existe un usuario con ese correo." });

    var worker = new ApplicationUser
    {
        UserName = email,
        Email = email,
        EmailConfirmed = true,
        FullName = fullName,
        IsActive = true,
        LockoutEnabled = true
    };
    var created = await users.CreateAsync(worker, request.Password ?? "");
    if (!created.Succeeded)
        return Results.BadRequest(new { message = "No se pudo crear el trabajador.", errors = created.Errors.Select(error => error.Description) });

    var assigned = await users.AddToRoleAsync(worker, "Trabajador");
    if (!assigned.Succeeded)
    {
        await users.DeleteAsync(worker);
        return Results.Problem("No se pudo asignar el rol de trabajador.");
    }

    return Results.Created($"/api/admin/workers/{worker.Id}",
        new WorkerResponse(worker.Id, worker.FullName, worker.Email!, worker.IsActive, ["Trabajador"], worker.ProfilePhoto));
});

admin.MapPut("/workers/{id}/active", async (
    string id,
    WorkerActiveRequest request,
    UserManager<ApplicationUser> users,
    AppDbContext database) =>
{
    var worker = await users.FindByIdAsync(id);
    if (worker is null) return Results.NotFound(new { message = "No se encontró el trabajador." });
    if (await users.IsInRoleAsync(worker, "Admin"))
        return Results.BadRequest(new { message = "No se pueden desactivar cuentas administradoras desde esta pantalla." });
    if (!request.IsActive && await database.AttendanceRecords.AnyAsync(record => record.EmployeeId == id && record.ClockOut == null))
        return Results.Conflict(new { message = "No se puede desactivar mientras tenga una jornada abierta." });

    worker.IsActive = request.IsActive;
    await users.UpdateAsync(worker);
    var roles = await users.GetRolesAsync(worker);
    return Results.Ok(new WorkerResponse(worker.Id, worker.FullName, worker.Email ?? "", worker.IsActive, roles.ToArray(), worker.ProfilePhoto));
});

var attendance = app.MapGroup("/api/attendance").RequireAuthorization();
attendance.MapGet("", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return Results.Unauthorized();
    IQueryable<AttendanceRecord> query = database.AttendanceRecords.AsNoTracking().Include(record => record.Worksite);
    query = query.Where(record => record.EmployeeId == employeeId);

    var records = await query.OrderByDescending(record => record.ClockIn).Take(250)
        .Select(record => new AttendanceResponse(
            record.Id,
            record.EmployeeId,
            record.EmployeeName,
            record.Worksite!.Name,
            record.WorksiteId,
            record.ClockIn,
            record.ClockOut,
            record.BreakStartedAt,
            record.BreakDurationSeconds))
        .ToArrayAsync();
    return Results.Ok(records);
});

attendance.MapGet("/change-requests", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return Results.Unauthorized();
    var requests = await database.AttendanceChangeRequests.AsNoTracking()
        .Where(request => request.EmployeeId == employeeId)
        .OrderByDescending(request => request.SubmittedAtUtc)
        .Take(100)
        .ToListAsync();
    return Results.Ok(requests.Select(ToChangeRequestResponse));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

attendance.MapPost("/change-requests", async (
    AttendanceChangeCreateRequest request,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users,
    AppDbContext database) =>
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return Results.Unauthorized();
    var employee = await users.FindByIdAsync(employeeId);
    if (employee is null || !employee.IsActive) return Results.Unauthorized();

    var reason = request.Reason?.Trim();
    if (string.IsNullOrWhiteSpace(reason) || reason.Length < 8 || reason.Length > 1000)
        return Results.BadRequest(new { message = "Explica el motivo con entre 8 y 1000 caracteres." });
    if (request.ClockOut <= request.ClockIn)
        return Results.BadRequest(new { message = "La hora de salida debe ser posterior a la de entrada." });
    if (request.ClockIn > DateTimeOffset.UtcNow || request.ClockOut > DateTimeOffset.UtcNow)
        return Results.BadRequest(new { message = "Solo puedes solicitar correcciones de jornadas ya transcurridas." });
    if ((request.ClockOut - request.ClockIn).TotalHours > 24)
        return Results.BadRequest(new { message = "La jornada solicitada no puede superar 24 horas." });

    var worksite = await database.Worksites.FirstOrDefaultAsync(item => item.Id == request.WorksiteId && item.IsActive);
    if (worksite is null) return Results.BadRequest(new { message = "Selecciona una obra activa." });

    AttendanceRecord? original = null;
    if (!string.IsNullOrWhiteSpace(request.AttendanceRecordId))
    {
        if (!Guid.TryParse(request.AttendanceRecordId, out var attendanceId))
            return Results.BadRequest(new { message = "El fichaje seleccionado no es válido." });
        original = await database.AttendanceRecords.Include(record => record.Worksite).FirstOrDefaultAsync(record =>
            record.Id == attendanceId && record.EmployeeId == employeeId);
        if (original is null) return Results.NotFound(new { message = "No se encontró el fichaje que quieres corregir." });
        if (original.ClockOut is null)
            return Results.Conflict(new { message = "No se puede solicitar una corrección para una jornada que sigue abierta." });
        if (original.BreakDurationSeconds > (long)(request.ClockOut - request.ClockIn).TotalSeconds)
            return Results.BadRequest(new { message = "La duración solicitada no puede ser menor que las pausas de ese fichaje." });
        if (await database.AttendanceChangeRequests.AnyAsync(item =>
                item.AttendanceRecordId == original.Id.ToString() && item.Status == "Pendiente"))
            return Results.Conflict(new { message = "Ya hay una solicitud pendiente para ese fichaje." });
    }

    var change = new AttendanceChangeRequest
    {
        Id = Guid.NewGuid().ToString(),
        EmployeeId = employee.Id,
        EmployeeName = employee.FullName,
        AttendanceRecordId = original?.Id.ToString(),
        OriginalClockIn = original?.ClockIn,
        OriginalClockOut = original?.ClockOut,
        OriginalWorksiteId = original?.WorksiteId,
        OriginalWorksiteName = original?.Worksite?.Name,
        WorksiteId = worksite.Id,
        WorksiteName = worksite.Name,
        ClockIn = request.ClockIn.UtcDateTime,
        ClockOut = request.ClockOut.UtcDateTime,
        Reason = reason,
        Status = "Pendiente",
        SubmittedAtUtc = DateTime.UtcNow
    };
    database.AttendanceChangeRequests.Add(change);
    await database.SaveChangesAsync();
    return Results.Created($"/api/attendance/change-requests/{change.Id}", ToChangeRequestResponse(change));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

attendance.MapPost("/clock-in", async (
    ClockInRequest request,
    ClaimsPrincipal principal,
    UserManager<ApplicationUser> users,
    AppDbContext database) =>
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return Results.Unauthorized();

    var employee = await users.FindByIdAsync(employeeId);
    if (employee is null || !employee.IsActive) return Results.Unauthorized();
    if (await database.AttendanceRecords.AnyAsync(record => record.EmployeeId == employeeId && record.ClockOut == null))
        return Results.Conflict(new { message = "Ya tienes una jornada abierta." });

    var worksite = await database.Worksites.FirstOrDefaultAsync(item => item.Id == request.WorksiteId && item.IsActive);
    if (worksite is null) return Results.BadRequest(new { message = "Selecciona una obra activa." });

    var record = new AttendanceRecord
    {
        Id = Guid.NewGuid(),
        EmployeeId = employee.Id,
        EmployeeName = employee.FullName,
        WorksiteId = worksite.Id,
        ClockIn = DateTime.UtcNow
    };
    database.AttendanceRecords.Add(record);
    database.AttendanceAuditEntries.Add(CreateAttendanceAuditEntry(
        principal, record, "Entrada registrada", $"Entrada en {worksite.Name}."));
    try
    {
        await database.SaveChangesAsync();
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { message = "Ya tienes una jornada abierta." });
    }

    return Results.Created($"/api/attendance/{record.Id}",
        new AttendanceResponse(record.Id, record.EmployeeId, record.EmployeeName, worksite.Name, worksite.Id,
            record.ClockIn, record.ClockOut, record.BreakStartedAt, record.BreakDurationSeconds));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

attendance.MapPost("/clock-out", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var record = await GetOpenRecordAsync(principal, database);
    if (record is null) return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });

    var now = DateTime.UtcNow;
    if (record.BreakStartedAt is { } breakStarted)
    {
        record.BreakDurationSeconds += (long)(now - breakStarted).TotalSeconds;
        record.BreakStartedAt = null;
    }
    record.ClockOut = now;
    database.AttendanceAuditEntries.Add(CreateAttendanceAuditEntry(
        principal, record, "Salida registrada", $"Salida registrada a las {now:HH:mm} UTC. Pausas acumuladas: {record.BreakDurationSeconds / 60} min."));
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

attendance.MapPost("/break-start", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var record = await GetOpenRecordAsync(principal, database);
    if (record is null) return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });
    if (record.BreakStartedAt is not null) return Results.Conflict(new { message = "Ya estás en una pausa." });

    record.BreakStartedAt = DateTime.UtcNow;
    database.AttendanceAuditEntries.Add(CreateAttendanceAuditEntry(
        principal, record, "Pausa iniciada", $"Pausa iniciada a las {record.BreakStartedAt.Value:HH:mm} UTC."));
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

attendance.MapPost("/break-end", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var record = await GetOpenRecordAsync(principal, database);
    if (record is null) return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });
    if (record.BreakStartedAt is not { } breakStarted)
        return Results.Conflict(new { message = "No tienes ninguna pausa activa." });

    var now = DateTime.UtcNow;
    record.BreakDurationSeconds += (long)(now - breakStarted).TotalSeconds;
    record.BreakStartedAt = null;
    database.AttendanceAuditEntries.Add(CreateAttendanceAuditEntry(
        principal, record, "Pausa finalizada", $"Pausa de {(long)(now - breakStarted).TotalMinutes} min finalizada; total acumulado: {record.BreakDurationSeconds / 60} min."));
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador", "Admin"));

if (serveFrontend)
    app.MapFallbackToFile("index.html");

app.Run();

static async Task<AttendanceRecord?> GetOpenRecordAsync(ClaimsPrincipal principal, AppDbContext database)
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return null;
    return await database.AttendanceRecords
        .FirstOrDefaultAsync(record => record.EmployeeId == employeeId && record.ClockOut == null);
}

static AttendanceAuditEntry CreateAttendanceAuditEntry(
    ClaimsPrincipal principal,
    AttendanceRecord record,
    string action,
    string details)
{
    var actorId = principal.FindFirstValue("sub")
        ?? throw new InvalidOperationException("La sesión no contiene un identificador de usuario.");
    return new AttendanceAuditEntry
    {
        AttendanceRecordId = record.Id,
        EmployeeId = record.EmployeeId,
        EmployeeName = record.EmployeeName,
        ActorUserId = actorId,
        ActorName = principal.FindFirstValue("name") ?? record.EmployeeName,
        ActorRole = principal.IsInRole("Admin") ? "Admin" : "Trabajador",
        Action = action,
        Details = details,
        OccurredAtUtc = DateTime.UtcNow
    };
}

static async Task<AttendanceResponse> ToResponseAsync(AttendanceRecord record, AppDbContext database)
{
    var worksite = await database.Worksites.AsNoTracking()
        .Where(item => item.Id == record.WorksiteId)
        .Select(item => item.Name)
        .SingleAsync();
    return new AttendanceResponse(record.Id, record.EmployeeId, record.EmployeeName, worksite, record.WorksiteId,
        record.ClockIn, record.ClockOut, record.BreakStartedAt, record.BreakDurationSeconds);
}

static AttendanceChangeRequestResponse ToChangeRequestResponse(AttendanceChangeRequest request) => new(
    request.Id,
    request.EmployeeId,
    request.EmployeeName,
    request.AttendanceRecordId,
    request.OriginalClockIn,
    request.OriginalClockOut,
    request.OriginalWorksiteId,
    request.OriginalWorksiteName,
    request.WorksiteId,
    request.WorksiteName,
    request.ClockIn,
    request.ClockOut,
    request.Reason,
    request.Status,
    request.SubmittedAtUtc,
    request.ReviewedAtUtc,
    request.ReviewedByName,
    request.ReviewNote);

record LoginRequest(string Email, string Password);
record ChangePasswordRequest(string CurrentPassword, string NewPassword);
record ProfileUpdateRequest(string FullName, string Email);
record ProfilePhotoUpdateRequest(string? ProfilePhoto);
record ForgotPasswordRequest(string Email);
record ResetPasswordRequest(string Email, string Token, string NewPassword);
record WorksiteRequest(string Name, string? Location);
record WorksiteUpdateRequest(string? Name, string? Location, bool? IsActive);
record WorkerCreateRequest(string Email, string FullName, string Password);
record WorkerActiveRequest(bool IsActive);
record ClockInRequest(int WorksiteId);
record AttendanceChangeCreateRequest(
    string? AttendanceRecordId,
    int WorksiteId,
    DateTimeOffset ClockIn,
    DateTimeOffset ClockOut,
    string Reason);
record AttendanceChangeReviewRequest(bool Approve, string? Note);
record WorksiteResponse(int Id, string Name, string? Location, bool IsActive);
record WorkerResponse(string Id, string FullName, string Email, bool IsActive, string[] Roles, string? ProfilePhoto);
record AttendanceResponse(
    Guid Id,
    string EmployeeId,
    string EmployeeName,
    string SiteName,
    int WorksiteId,
    DateTime ClockIn,
    DateTime? ClockOut,
    DateTime? BreakStartedAt,
    long BreakDurationSeconds);
record AttendanceAuditResponse(
    Guid Id,
    Guid? AttendanceRecordId,
    string EmployeeId,
    string EmployeeName,
    string ActorName,
    string ActorRole,
    string Action,
    string Details,
    DateTime OccurredAtUtc);
record AttendanceChangeRequestResponse(
    string Id,
    string EmployeeId,
    string EmployeeName,
    string? AttendanceRecordId,
    DateTime? OriginalClockIn,
    DateTime? OriginalClockOut,
    int? OriginalWorksiteId,
    string? OriginalWorksiteName,
    int WorksiteId,
    string WorksiteName,
    DateTime ClockIn,
    DateTime ClockOut,
    string Reason,
    string Status,
    DateTime SubmittedAtUtc,
    DateTime? ReviewedAtUtc,
    string? ReviewedByName,
    string? ReviewNote);
