using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Components.Authorization;
using ObjeX.Api.Auth;
using ObjeX.Api.Options;
using ObjeX.Core.Interfaces;
using ObjeX.Core.Models;
using ObjeX.Infrastructure.Data;
using ObjeX.Infrastructure.Hashing;
using ObjeX.Infrastructure.Health;
using ObjeX.Infrastructure.Metadata;
using ObjeX.Infrastructure.Options;
using ObjeX.Infrastructure.Storage;
using ObjeX.Web.Services;
using Radzen;

namespace ObjeX.Api.Startup;

/// <summary>Service registration, one method per concern. Program.cs composes these.</summary>
public static class ServiceCollectionExtensions
{
    /// <summary>Options resolved per request via IOptions; Program.cs binds the rest eagerly for host setup.</summary>
    public static IServiceCollection AddObjeXOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<S3Options>(configuration.GetSection(S3Options.SectionName));
        services.Configure<DefaultAdminOptions>(configuration.GetSection(DefaultAdminOptions.SectionName));
        services.Configure<SearchOptions>(configuration.GetSection(SearchOptions.SectionName));

        return services;
    }

    public static IServiceCollection AddObjeXDatabase(this IServiceCollection services, DatabaseOptions database, IHostEnvironment environment)
    {
        // A scoped context would live as long as a Blazor circuit; AddDbContextFactory also registers the scoped ObjeXDbContext that Identity and the endpoints use.
        services.AddDbContextFactory<ObjeXDbContext>(options =>
        {
            if (database.IsPostgreSql)
                options.UseNpgsql(database.ConnectionString, o =>
                {
                    o.CommandTimeout(30);
                    o.MigrationsAssembly("ObjeX.Migrations.PostgreSql");
                });
            else
                options.UseSqlite(database.ConnectionString, o => o.CommandTimeout(30));

            options.UseSnakeCaseNamingConvention();

            if (environment.IsDevelopment())
            {
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }
        });

        // Login cookies and antiforgery tokens stay valid across restarts and image upgrades. The default store is
        // the user profile, which the container does not have. The fixed name keeps the keys valid when the content root moves.
        services.AddDataProtection()
            .SetApplicationName("ObjeX")
            .PersistKeysToDbContext<ObjeXDbContext>();

        if (database.IsPostgreSql)
        {
            services.AddSingleton<SearchIndexBuilder>();
            services.AddSingleton<ISearchIndex>(sp => sp.GetRequiredService<SearchIndexBuilder>());
            services.AddHostedService(sp => sp.GetRequiredService<SearchIndexBuilder>());
        }
        else
        {
            services.AddSingleton<ISearchIndex, NoSearchIndex>();
        }

        return services;
    }

    public static IServiceCollection AddObjeXStorage(this IServiceCollection services, string blobBasePath, long minimumFreeDiskBytes)
    {
        services.AddScoped<IMetadataService, EfCoreMetadataService>();
        services.AddSingleton<IKeyGate, KeyGate>();
        services.AddSingleton<IStorageQuotaService, StorageQuotaService>();
        services.AddSingleton<IHashService, Sha256HashService>();
        services.AddSingleton<IStorageSpaceService>(_ => new StorageSpaceService(blobBasePath, minimumFreeDiskBytes));

        // Registered under the concrete type first so Hangfire jobs can take it directly (BasePath is
        // internal to Infrastructure), then aliased to the interface for everyone else.
        services.AddSingleton(sp => new FileSystemStorageService(
            blobBasePath,
            sp.GetRequiredService<IHashService>(),
            sp.GetRequiredService<ILogger<FileSystemStorageService>>()));
        services.AddSingleton<IObjectStorageService>(sp => sp.GetRequiredService<FileSystemStorageService>());

        services.AddHealthChecks()
            .AddDbContextCheck<ObjeXDbContext>(tags: ["ready"])
            .AddCheck<BlobStorageHealthCheck>("blob_storage", tags: ["ready"]);

        return services;
    }

    public static IServiceCollection AddObjeXIdentity(this IServiceCollection services, AuthOptions auth)
    {
        services.AddIdentity<User, IdentityRole>(options =>
            {
                // Relaxed password rules for MVP
                options.Password.RequireDigit = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 4;
                options.User.RequireUniqueEmail = true;

                // Per-account lockout on failed logins (see AuthOptions). Enforced via lockoutOnFailure in AccountEndpoints.
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = auth.Lockout.MaxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(auth.Lockout.DurationMinutes);
            })
            .AddEntityFrameworkStores<ObjeXDbContext>()
            .AddDefaultTokenProviders()
            .AddClaimsPrincipalFactory<UserClaimsPrincipalFactory<User, IdentityRole>>();

        services.Configure<SecurityStampValidatorOptions>(options =>
            options.ValidationInterval = RevalidatingIdentityStateProvider.Interval);

        services.AddAuthentication(options =>
        {
            options.DefaultScheme = IdentityConstants.ApplicationScheme;
            options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
        });
        services.AddAuthorization();

        services.ConfigureApplicationCookie(options =>
        {
            options.ExpireTimeSpan = TimeSpan.FromMinutes(60);
            options.SlidingExpiration = true;

            // API callers expect status codes, not a redirect to the login page.
            options.Events.OnRedirectToLogin = ctx => StatusOrRedirect(ctx, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = ctx => StatusOrRedirect(ctx, StatusCodes.Status403Forbidden);
        });

        return services;

        static Task StatusOrRedirect(Microsoft.AspNetCore.Authentication.RedirectContext<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions> ctx, int statusCode)
        {
            if (ctx.Request.Path.StartsWithSegments("/api"))
                ctx.Response.StatusCode = statusCode;
            else
                ctx.Response.Redirect(ctx.RedirectUri);
            return Task.CompletedTask;
        }
    }

    public static IServiceCollection AddObjeXBlazor(this IServiceCollection services)
    {
        services.AddRazorComponents()
            .AddInteractiveServerComponents();
        services.AddHttpContextAccessor();
        services.AddRadzenComponents();
        services.AddScoped<ThemeService>();
        services.AddScoped<BrowserTimeZone>();
        services.AddScoped<UiPreferences>();
        services.AddScoped<CommandPaletteState>();
        services.AddScoped<UiClock>();
        services.AddCascadingAuthenticationState();
        services.AddScoped<AuthenticationStateProvider, RevalidatingIdentityStateProvider>();
        services.AddResponseCompression(options => options.EnableForHttps = true);

        return services;
    }
}
