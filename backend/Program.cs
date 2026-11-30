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

var serveLocalFrontend = builder.Environment.IsDevelopment() && Directory.Exists(localFrontendPath);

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
    .AddSignInManager();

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
if (serveLocalFrontend)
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

auth.MapGet("/me", (ClaimsPrincipal principal) => Results.Ok(new
{
    id = principal.FindFirstValue("sub"),
    name = principal.FindFirstValue("name"),
    email = principal.FindFirstValue("email"),
    roles = principal.FindAll("role").Select(claim => claim.Value).ToArray()
})).RequireAuthorization();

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
        response.Add(new WorkerResponse(worker.Id, worker.FullName, worker.Email ?? "", worker.IsActive, roles.ToArray()));
    }
    return Results.Ok(response);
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
        new WorkerResponse(worker.Id, worker.FullName, worker.Email!, worker.IsActive, ["Trabajador"]));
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
    return Results.Ok(new WorkerResponse(worker.Id, worker.FullName, worker.Email ?? "", worker.IsActive, roles.ToArray()));
});

var attendance = app.MapGroup("/api/attendance").RequireAuthorization();
attendance.MapGet("", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    IQueryable<AttendanceRecord> query = database.AttendanceRecords.AsNoTracking().Include(record => record.Worksite);
    if (!principal.IsInRole("Admin"))
    {
        var employeeId = principal.FindFirstValue("sub");
        query = query.Where(record => record.EmployeeId == employeeId);
    }

    var records = await query.OrderByDescending(record => record.ClockIn).Take(250)
        .Select(record => new AttendanceResponse(
            record.Id,
            record.EmployeeId,
            record.EmployeeName,
            record.Worksite!.Name,
            record.ClockIn,
            record.ClockOut,
            record.BreakStartedAt,
            record.BreakDurationSeconds))
        .ToArrayAsync();
    return Results.Ok(records);
});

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
    try
    {
        await database.SaveChangesAsync();
    }
    catch (DbUpdateException)
    {
        return Results.Conflict(new { message = "Ya tienes una jornada abierta." });
    }

    return Results.Created($"/api/attendance/{record.Id}",
        new AttendanceResponse(record.Id, record.EmployeeId, record.EmployeeName, worksite.Name,
            record.ClockIn, record.ClockOut, record.BreakStartedAt, record.BreakDurationSeconds));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador"));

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
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador"));

attendance.MapPost("/break-start", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var record = await GetOpenRecordAsync(principal, database);
    if (record is null) return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });
    if (record.BreakStartedAt is not null) return Results.Conflict(new { message = "Ya estás en una pausa." });

    record.BreakStartedAt = DateTime.UtcNow;
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador"));

attendance.MapPost("/break-end", async (ClaimsPrincipal principal, AppDbContext database) =>
{
    var record = await GetOpenRecordAsync(principal, database);
    if (record is null) return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });
    if (record.BreakStartedAt is not { } breakStarted)
        return Results.Conflict(new { message = "No tienes ninguna pausa activa." });

    var now = DateTime.UtcNow;
    record.BreakDurationSeconds += (long)(now - breakStarted).TotalSeconds;
    record.BreakStartedAt = null;
    await database.SaveChangesAsync();
    return Results.Ok(await ToResponseAsync(record, database));
}).RequireAuthorization(policy => policy.RequireRole("Trabajador"));

if (serveLocalFrontend)
    app.MapFallbackToFile("index.html");

app.Run();

static async Task<AttendanceRecord?> GetOpenRecordAsync(ClaimsPrincipal principal, AppDbContext database)
{
    var employeeId = principal.FindFirstValue("sub");
    if (employeeId is null) return null;
    return await database.AttendanceRecords
        .FirstOrDefaultAsync(record => record.EmployeeId == employeeId && record.ClockOut == null);
}

static async Task<AttendanceResponse> ToResponseAsync(AttendanceRecord record, AppDbContext database)
{
    var worksite = await database.Worksites.AsNoTracking()
        .Where(item => item.Id == record.WorksiteId)
        .Select(item => item.Name)
        .SingleAsync();
    return new AttendanceResponse(record.Id, record.EmployeeId, record.EmployeeName, worksite,
        record.ClockIn, record.ClockOut, record.BreakStartedAt, record.BreakDurationSeconds);
}

record LoginRequest(string Email, string Password);
record WorksiteRequest(string Name, string? Location);
record WorksiteUpdateRequest(string? Name, string? Location, bool? IsActive);
record WorkerCreateRequest(string Email, string FullName, string Password);
record WorkerActiveRequest(bool IsActive);
record ClockInRequest(int WorksiteId);
record WorksiteResponse(int Id, string Name, string? Location, bool IsActive);
record WorkerResponse(string Id, string FullName, string Email, bool IsActive, string[] Roles);
record AttendanceResponse(
    Guid Id,
    string EmployeeId,
    string EmployeeName,
    string SiteName,
    DateTime ClockIn,
    DateTime? ClockOut,
    DateTime? BreakStartedAt,
    long BreakDurationSeconds);
