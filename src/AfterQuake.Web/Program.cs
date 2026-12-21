using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using System.Security.Claims;
using System.Threading.RateLimiting;
using AfterQuake.Application.Interfaces;
using AfterQuake.Domain.Interfaces;
using AfterQuake.Infrastructure.Data;
using AfterQuake.Infrastructure.Services;
using AfterQuake.Web.Hubs;
using AfterQuake.Web.Middleware;
using AfterQuake.Web.HealthChecks;
using AfterQuake.Web.Services;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.ApplicationInsights;
using Microsoft.ApplicationInsights.Extensibility;
using FluentValidation;
using FluentValidation.AspNetCore;
using StackExchange.Redis;

namespace AfterQuake.Web;

public partial class Program
{
    /// <summary>Esquema que decide, por solicitud, si autenticar con JWT o con la cookie de Identity.</summary>
    private const string SmartScheme = "CookieOrBearer";

    public static async Task Main(string[] args)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .WriteTo.Console()
            .WriteTo.File("logs/afterquake-.log", rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30)
            .WriteTo.ApplicationInsights(
                TelemetryConfiguration.CreateDefault(),
                TelemetryConverter.Traces)
            .Enrich.FromLogContext()
            .CreateLogger();

        try
        {
            Log.Information("Starting AfterQuake application");

            var builder = WebApplication.CreateBuilder(args);

            var aiConnStr = builder.Configuration["ApplicationInsights:ConnectionString"];
            if (!string.IsNullOrWhiteSpace(aiConnStr))
            {
                builder.Services.AddApplicationInsightsTelemetry(options =>
                {
                    options.ConnectionString = aiConnStr;
                });
            }

            builder.Host.UseSerilog();

            var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException("Connection string 'DefaultConnection' not found in configuration.");

            var redisConnectionString = builder.Configuration.GetConnectionString("Redis");
            var redisEnabled = builder.Configuration.GetValue<bool>("Redis:Enabled");
            if (redisEnabled && string.IsNullOrWhiteSpace(redisConnectionString))
                throw new InvalidOperationException("Redis:Enabled es true pero falta ConnectionStrings:Redis.");

            // Database
            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(connectionString, sqlOptions =>
                {
                    sqlOptions.EnableRetryOnFailure(5);
                    sqlOptions.CommandTimeout(30);
                }));

            // Identity
            builder.Services.AddIdentity<AfterQuake.Domain.Entities.ApplicationUser, IdentityRole>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Password.RequireUppercase = true;
                options.Password.RequiredLength = 12;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.MaxFailedAccessAttempts = 3;
                options.User.RequireUniqueEmail = true;
                options.SignIn.RequireConfirmedAccount = true;
                options.Tokens.AuthenticatorTokenProvider = TokenOptions.DefaultAuthenticatorProvider;
            })
            .AddErrorDescriber<AfterQuake.Web.Services.SpanishIdentityErrorDescriber>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

            // Distributed Cache + Data Protection. With several replicas the keys that
            // encrypt cookies and antiforgery tokens must be shared, or users get logged out
            // and forms fail whenever the load balancer switches instance.
            if (redisEnabled)
            {
                var redis = ConnectionMultiplexer.Connect(redisConnectionString!);
                builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
                builder.Services.AddStackExchangeRedisCache(options =>
                {
                    options.ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(redis);
                    options.InstanceName = "AfterQuake:";
                });
                builder.Services.AddDataProtection()
                    .SetApplicationName("AfterQuake")
                    .PersistKeysToStackExchangeRedis(redis, "AfterQuake:DataProtection-Keys");
            }
            else
            {
                builder.Services.AddDistributedMemoryCache();
            }

            // DI - Domain/Application/Infrastructure services
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddSingleton<ILocalizationService, LocalizationService>();
            builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
            builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
            builder.Services.AddScoped<IEmergencyService, EmergencyService>();
            builder.Services.AddScoped<IPersonReportService, PersonReportService>();
            builder.Services.AddScoped<IHelpRequestService, HelpRequestService>();
            builder.Services.AddScoped<IShelterService, ShelterService>();
            builder.Services.AddScoped<IAlertService, AlertService>();
            builder.Services.AddScoped<IDashboardService, DashboardService>();
            builder.Services.AddScoped<INotificationService, NotificationService>();
            builder.Services.AddScoped<IFileUploadService, FileUploadService>();
            builder.Services.AddScoped<HaversineService>();
            builder.Services.AddScoped<IGeoService>(sp => sp.GetRequiredService<HaversineService>());
            builder.Services.AddScoped<IHaversineService>(sp => sp.GetRequiredService<HaversineService>());
            builder.Services.AddHttpClient<IGeocodingService, GeocodingService>(client =>
            {
                client.BaseAddress = new Uri("https://nominatim.openstreetmap.org");
                client.DefaultRequestHeaders.Add("User-Agent", "AfterQuake/1.0");
                client.Timeout = TimeSpan.FromSeconds(10);
            });
            builder.Services.AddHostedService<DatabaseSeedService>();
            builder.Services.AddHostedService<BackgroundJobsService>();
            builder.Services.AddSingleton<JwtService>();
            builder.Services.AddSingleton<CaptchaService>();
            builder.Services.AddSingleton<MetricsService>();
            builder.Services.AddTransient<EmailService>();
            builder.Services.AddScoped<ExportService>();
            builder.Services.AddScoped<SlaService>();
            builder.Services.AddScoped<IEmergencyBroadcastService, EmergencyBroadcastService>();

            // JWT Configuration
            var jwtSigningKey = JwtService.ResolveSigningKey(builder.Configuration, builder.Environment);
            var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "AfterQuake";
            var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "AfterQuakeAPI";

            // AddIdentity makes the Identity cookie the default scheme, which means a JWT is
            // never even looked at. The policy scheme below picks the right handler per request.
            builder.Services.AddAuthentication(options =>
                {
                    options.DefaultScheme = SmartScheme;
                    options.DefaultAuthenticateScheme = SmartScheme;
                    options.DefaultChallengeScheme = SmartScheme;
                    options.DefaultForbidScheme = SmartScheme;
                })
                .AddPolicyScheme(SmartScheme, "Cookie o JWT", options =>
                {
                    options.ForwardDefaultSelector = context =>
                    {
                        var authorization = context.Request.Headers.Authorization.ToString();
                        if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                            return JwtBearerDefaults.AuthenticationScheme;
                        if (context.Request.Path.StartsWithSegments("/hubs") &&
                            !string.IsNullOrEmpty(context.Request.Query["access_token"]))
                            return JwtBearerDefaults.AuthenticationScheme;
                        return IdentityConstants.ApplicationScheme;
                    };
                })
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ValidIssuer = jwtIssuer,
                        ValidAudience = jwtAudience,
                        IssuerSigningKey = jwtSigningKey,
                        ClockSkew = TimeSpan.FromMinutes(1)
                    };
                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = context =>
                        {
                            if (context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                            {
                                var accessToken = context.Request.Query["access_token"];
                                if (!string.IsNullOrEmpty(accessToken))
                                    context.Token = accessToken;
                            }
                            return Task.CompletedTask;
                        }
                    };
                });

            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                // Lax: with Strict, opening the site from an e-mail or WhatsApp link looked signed out.
                options.Cookie.SameSite = SameSiteMode.Lax;
                // API and hub clients cannot follow an HTML login redirect: answer with a status code.
                options.Events.OnRedirectToLogin = context => RedirectOrStatus(context.HttpContext, context.RedirectUri, StatusCodes.Status401Unauthorized);
                options.Events.OnRedirectToAccessDenied = context => RedirectOrStatus(context.HttpContext, context.RedirectUri, StatusCodes.Status403Forbidden);
            });

            builder.Services.AddAuthorization(options =>
            {
                options.AddPolicy("RequireAdmin", policy => policy.RequireRole("Administrator", "SuperAdministrator"));
                options.AddPolicy("RequireSuperAdmin", policy => policy.RequireRole("SuperAdministrator"));
                options.AddPolicy("RequireVerified", policy => policy.RequireRole("Citizen", "Volunteer", "ReliefOrganization", "Administrator", "SuperAdministrator"));
            });

            // MVC + FluentValidation
            builder.Services.AddControllersWithViews(options =>
            {
                options.Filters.Add<AfterQuake.Web.Filters.SecurityHeadersFilter>();
            })
            .AddControllersAsServices();

            builder.Services.AddFluentValidationAutoValidation();
            builder.Services.AddValidatorsFromAssemblyContaining<AfterQuake.Application.Validators.CreateEmergencyReportValidator>();
            builder.Services.AddValidatorsFromAssemblyContaining<Program>();

            // SignalR (with Redis backplane for scale-out if enabled)
            var signalR = builder.Services.AddSignalR(options =>
            {
                options.EnableDetailedErrors = builder.Environment.IsDevelopment();
                options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                options.ClientTimeoutInterval = TimeSpan.FromSeconds(30);
                options.MaximumReceiveMessageSize = 128 * 1024;
            });

            if (redisEnabled)
            {
                signalR.AddStackExchangeRedis(redisConnectionString!, options =>
                {
                    options.Configuration.ChannelPrefix = RedisChannel.Literal("AfterQuake");
                });
            }

            // Health Checks
            var healthChecks = builder.Services.AddHealthChecks()
                .AddDbContextCheck<ApplicationDbContext>(name: "database", tags: new[] { "ready" })
                .AddCheck<AfterQuakeHealthCheck>("afterquake_seed", tags: new[] { "ready" });

            if (redisEnabled)
            {
                healthChecks.AddRedis(redisConnectionString!, name: "redis", tags: new[] { "ready" });
            }

            builder.Services.AddResponseCompression(options =>
            {
                options.EnableForHttps = true;
            });

            builder.Services.AddHsts(options =>
            {
                options.MaxAge = TimeSpan.FromDays(365);
                options.IncludeSubDomains = true;
            });

            // Behind nginx/App Service the TCP peer is the proxy: without this every client
            // shares one IP, so one attacker's failed logins would block everybody.
            if (builder.Configuration.GetValue<bool>("ReverseProxy:Enabled"))
            {
                builder.Services.Configure<ForwardedHeadersOptions>(options =>
                {
                    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                    options.ForwardLimit = 1;
                    options.KnownNetworks.Clear();
                    options.KnownProxies.Clear();
                });
            }

            // Rate Limiting
            builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

                options.AddPolicy("ApiRateLimit", context => FixedWindow(context, "api", 100));
                options.AddPolicy("StrictRateLimit", context => FixedWindow(context, "strict", 10));
                // Anonymous SOS reports: generous enough for many people behind one carrier NAT.
                options.AddPolicy("EmergencyPost", context => FixedWindow(context, "sos", 20));
            });

            builder.Services.AddAntiforgery(options =>
            {
                options.HeaderName = "X-CSRF-TOKEN";
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            });

            builder.Services.AddHttpClient();
            builder.Services.AddMemoryCache();

            var allowedOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>())
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .ToArray();
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("EmergencyApp", policy =>
                {
                    if (allowedOrigins.Length > 0)
                        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
                    else
                        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
                });
            });

            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "AfterQuake API",
                    Version = "v1",
                    Description = "API de Respuesta y Coordinación ante Terremotos"
                });
                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Ingresa tu token JWT"
                });
                options.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                        new OpenApiSecurityScheme
                        {
                            Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
                        },
                        Array.Empty<string>()
                    }
                });
            });

            var app = builder.Build();

            if (app.Configuration.GetValue<bool>("ReverseProxy:Enabled"))
                app.UseForwardedHeaders();

            // Middleware pipeline
            if (app.Environment.IsDevelopment())
            {
                app.UseDeveloperExceptionPage();
            }
            else
            {
                app.UseExceptionHandler("/error/500");
                // API clients get JSON, never the HTML error page.
                app.UseWhen(ctx => IsApiOrHub(ctx.Request.Path), api => api.UseExceptionHandler(errorApp =>
                    errorApp.Run(async ctx =>
                    {
                        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        await ctx.Response.WriteAsJsonAsync(new { error = "Error interno. Intenta nuevamente." });
                    })));
                app.UseHsts();
            }
            app.UseWhen(ctx => !IsApiOrHub(ctx.Request.Path), web => web.UseStatusCodePagesWithReExecute("/error/{0}"));

            app.UseResponseCompression();
            app.UseHttpsRedirection();

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI(options =>
                {
                    options.SwaggerEndpoint("/swagger/v1/swagger.json", "AfterQuake API v1");
                    options.RoutePrefix = "swagger";
                });
            }

            // PWA - static files. Only content-addressed files (versioned query string or
            // GUID-named uploads) may be cached forever; the rest must be revalidated or
            // users keep stale CSS/JS after every deploy.
            app.UseStaticFiles(new StaticFileOptions
            {
                OnPrepareResponse = ctx =>
                {
                    var request = ctx.Context.Request;
                    string cacheControl;
                    if (ctx.File.Name.Contains("service-worker") || ctx.File.Name == "manifest.json")
                        cacheControl = "no-cache";
                    else if (request.Query.ContainsKey("v") || request.Path.StartsWithSegments("/uploads") || request.Path.StartsWithSegments("/lib"))
                        cacheControl = "public, max-age=31536000, immutable";
                    else
                        cacheControl = "public, max-age=3600";
                    ctx.Context.Response.Headers.CacheControl = cacheControl;
                }
            });

            app.UseRouting();

            app.UseCors("EmergencyApp");
            app.UseIpBlocking();
            app.UseAuthentication();
            app.UseRateLimiting();
            app.UseRateLimiter();
            app.UseLocalization();
            app.UseAuthorization();
            app.UsePasswordExpiration();

            // Health check endpoint
            app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("ready"),
                ResponseWriter = async (context, report) =>
                {
                    context.Response.ContentType = "application/json";
                    var json = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        status = report.Status.ToString(),
                        checks = report.Entries.Select(e => new
                        {
                            name = e.Key,
                            status = e.Value.Status.ToString(),
                            duration = e.Value.Duration.TotalMilliseconds
                        }),
                        duration = report.TotalDuration.TotalMilliseconds
                    });
                    await context.Response.WriteAsync(json);
                }
            });

            app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
            {
                Predicate = _ => false
            });

            // Routes. "/Admin/Dashboard" must reach AdminController: the generic area
            // route would read "Dashboard" as a controller name and return 404.
            app.MapAreaControllerRoute(
                name: "admin",
                areaName: "Admin",
                pattern: "Admin/{action=Dashboard}/{id?}",
                defaults: new { controller = "Admin" });

            app.MapControllerRoute(
                name: "areas",
                pattern: "{area:exists}/{controller=Admin}/{action=Dashboard}/{id?}");

            app.MapControllerRoute(
                name: "default",
                pattern: "{controller=Home}/{action=Index}/{id?}");

            app.MapGet("/metrics", (MetricsService metrics) => Results.Content(metrics.PrometheusFormat(), "text/plain"));

            app.MapPost("/csp-report", async (HttpContext context) =>
            {
                const int maxReportLength = 16 * 1024;
                var buffer = new char[maxReportLength];
                using var reader = new StreamReader(context.Request.Body);
                var read = await reader.ReadBlockAsync(buffer, 0, buffer.Length);
                Log.Warning("CSP Violation: {Report}", new string(buffer, 0, read));
                return Results.NoContent();
            }).RequireRateLimiting("StrictRateLimit");

            app.MapHub<NotificationHub>("/hubs/notifications");
            app.MapHub<EmergencyHub>("/hubs/emergency");

            Log.Information("AfterQuake started successfully");
            await app.RunAsync();
        }
        catch (Exception ex) when (ex is not HostAbortedException)
        {
            Log.Fatal(ex, "Application terminated unexpectedly");
            // Rethrow so the process exits non-zero and the orchestrator restarts it.
            throw;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static bool IsApiOrHub(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs");

    private static Task RedirectOrStatus(HttpContext context, string redirectUri, int statusCode)
    {
        if (IsApiOrHub(context.Request.Path))
            context.Response.StatusCode = statusCode;
        else
            context.Response.Redirect(redirectUri);
        return Task.CompletedTask;
    }

    private static RateLimitPartition<string> FixedWindow(HttpContext context, string policy, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: $"{policy}:{context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            });
}
