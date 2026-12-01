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
