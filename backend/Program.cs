var builder = WebApplication.CreateBuilder(args);

var allowedOrigins = builder.Configuration["CORS_ORIGINS"]?
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    ?? ["http://localhost:4200"];

builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors();

var records = new List<AttendanceRecord>();
var gate = new object();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

app.MapGet("/api/attendance", (string employeeName) =>
{
    var name = employeeName.Trim();
    if (string.IsNullOrWhiteSpace(name))
        return Results.BadRequest(new { message = "El nombre es obligatorio." });

    lock (gate)
        return Results.Ok(records
            .Where(record => record.EmployeeName.Equals(name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(record => record.ClockIn)
            .ToArray());
});

app.MapPost("/api/attendance/clock-in", (ClockInRequest request) =>
{
    var name = request.EmployeeName.Trim();
    if (string.IsNullOrWhiteSpace(name))
        return Results.BadRequest(new { message = "El nombre es obligatorio." });

    lock (gate)
    {
        if (records.Any(record => record.EmployeeName.Equals(name, StringComparison.OrdinalIgnoreCase) && record.ClockOut is null))
            return Results.Conflict(new { message = "Ya tienes una jornada abierta." });

        var siteName = string.IsNullOrWhiteSpace(request.SiteName) ? "Sin obra" : request.SiteName.Trim();
        var record = new AttendanceRecord(Guid.NewGuid(), name, siteName, DateTimeOffset.Now, null, null, 0);
        records.Add(record);
        return Results.Created($"/api/attendance/{record.Id}", record);
    }
});

app.MapPost("/api/attendance/clock-out", (ClockRequest request) =>
{
    var name = request.EmployeeName.Trim();
    if (string.IsNullOrWhiteSpace(name))
        return Results.BadRequest(new { message = "El nombre es obligatorio." });

    lock (gate)
    {
        var index = records.FindLastIndex(record =>
            record.EmployeeName.Equals(name, StringComparison.OrdinalIgnoreCase) && record.ClockOut is null);

        if (index < 0)
            return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });

        var now = DateTimeOffset.Now;
        var updated = records[index] with
        {
            ClockOut = now,
            BreakDurationSeconds = records[index].BreakDurationSeconds +
                (records[index].BreakStartedAt is { } breakStarted ? (long)(now - breakStarted).TotalSeconds : 0),
            BreakStartedAt = null
        };
        records[index] = updated;
        return Results.Ok(updated);
    }
});

app.MapPost("/api/attendance/break-start", (ClockRequest request) => UpdateOpenRecord(request, (record, now) =>
{
    if (record.BreakStartedAt is not null)
        return (null, "Ya estás en una pausa.");

    return (record with { BreakStartedAt = now }, null);
}));

app.MapPost("/api/attendance/break-end", (ClockRequest request) => UpdateOpenRecord(request, (record, now) =>
{
    if (record.BreakStartedAt is not { } breakStarted)
        return (null, "No tienes ninguna pausa activa.");

    return (record with
    {
        BreakStartedAt = null,
        BreakDurationSeconds = record.BreakDurationSeconds + (long)(now - breakStarted).TotalSeconds
    }, null);
}));

IResult UpdateOpenRecord(ClockRequest request, Func<AttendanceRecord, DateTimeOffset, (AttendanceRecord? Record, string? Error)> update)
{
    var name = request.EmployeeName.Trim();
    if (string.IsNullOrWhiteSpace(name))
        return Results.BadRequest(new { message = "El nombre es obligatorio." });

    lock (gate)
    {
        var index = records.FindLastIndex(record =>
            record.EmployeeName.Equals(name, StringComparison.OrdinalIgnoreCase) && record.ClockOut is null);
        if (index < 0)
            return Results.Conflict(new { message = "No tienes ninguna jornada abierta." });

        var (updated, error) = update(records[index], DateTimeOffset.Now);
        if (updated is null)
            return Results.Conflict(new { message = error });

        records[index] = updated;
        return Results.Ok(updated);
    }
}

app.Run();

record ClockRequest(string EmployeeName);
record ClockInRequest(string EmployeeName, string? SiteName);
record AttendanceRecord(
    Guid Id,
    string EmployeeName,
    string SiteName,
    DateTimeOffset ClockIn,
    DateTimeOffset? ClockOut,
    DateTimeOffset? BreakStartedAt,
    long BreakDurationSeconds);
