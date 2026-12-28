using Praxiom.App.Startup;
using Praxiom.Data;
using Praxiom.Repositories;
using Praxiom.Services.Backup;
using Praxiom.Services.Licensing;
using Praxiom.Services.Patients;
using Praxiom.Services.Pdf;
using Praxiom.Services.SqlLiteEncryption;
using Praxiom.Shared.Branding;
using Praxiom.Shared.State;

namespace Praxiom.App.Middleware;

internal static class ProgramServiceCollectionExtensions
{
    public static IServiceCollection AddPraxiomSecurity(
        this IServiceCollection services,
        IConfiguration configuration,
        bool useNegotiate,
        string allowedUsername)
    {
        services.AddPraxiomAuthorization(configuration, useNegotiate, allowedUsername);
        services.AddPraxiomAuthentication(configuration, useNegotiate);
        return services;
    }

    public static IServiceCollection AddPraxiomPresentation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddRazorPages();
        services.AddCascadingAuthenticationState();
        services.AddRazorComponents()
            .AddInteractiveServerComponents();
        services.AddScoped<ClinicSettingsState>();
        services.AddSingleton(configuration.GetSection("Branding").Get<ProductBrandingOptions>() ??
                              new ProductBrandingOptions());
        return services;
    }

    public static IServiceCollection AddPraxiomApplicationServices(
        this IServiceCollection services,
        IConfiguration configuration,
        string encryptionKey,
        string databaseRootPath,
        LaunchOptions launchOptions,
        string allowedUsername)
    {
        services.AddSqlLiteDbEncryption<ApplicationDbContext>(
            encryptionKey,
            databaseRootPath);

        services.AddPraxiomRepositories();
        services.AddScoped<PatientCsvExportService>();

        services.AddPdfServices();
        services.AddLocalLicenseServices(configuration);
        services.AddSingleton(launchOptions.CreateLicenseLaunchOverride());
        services.AddOnlineSqliteBackup(options =>
        {
            options.AppRootPath = databaseRootPath;
            options.PreferredWindowsUsername = OnlineBackupExtensions.ExtractUsername(allowedUsername);
        });

        return services;
    }
}
