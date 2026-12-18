using AfterQuake.Domain.Entities;
using AfterQuake.Infrastructure.Data;
using AfterQuake.Infrastructure.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AfterQuake.Infrastructure.Services;

public class DatabaseSeedService : IHostedService
{
    // Only for local development and tests; anywhere else Seed:AdminPassword must be set.
    private const string DevelopmentPassword = "AfterQuake2024!";

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<DatabaseSeedService> _logger;

    public DatabaseSeedService(IServiceProvider serviceProvider, IConfiguration configuration,
        IHostEnvironment environment, ILogger<DatabaseSeedService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await context.Database.EnsureCreatedAsync(cancellationToken);
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        var password = _configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password))
        {
            if (_environment.IsDevelopment() || _environment.IsEnvironment("Testing"))
                password = DevelopmentPassword;
            else
                _logger.LogWarning("Seed:AdminPassword no está configurado: no se crearán las cuentas iniciales de administración.");
        }

        await ApplicationDbContextSeed.SeedAsync(context, userManager, roleManager, password);

        foreach (var user in userManager.Users.ToList())
        {
            var token = await userManager.GetAuthenticationTokenAsync(user, "PasswordExpiration", "LastChanged");
            if (string.IsNullOrEmpty(token))
            {
                await userManager.SetAuthenticationTokenAsync(user, "PasswordExpiration", "LastChanged", DateTime.UtcNow.ToString("O"));
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
