using Praxiom.App.Middleware;
using Praxiom.App.Startup;
using Praxiom.Data;
using Praxiom.Services.Backup;
using Praxiom.Services.SqlLiteEncryption;
using Microsoft.Extensions.Hosting.WindowsServices;
using SQLitePCL;
using Serilog;

try
{
    raw.SetProvider(new SQLite3Provider_e_sqlcipher());
    Batteries_V2.Init();

    var builder = WebApplication.CreateBuilder(args);
    var configuration = builder.Configuration;
    var isWindowsService = OperatingSystem.IsWindows() && WindowsServiceHelpers.IsWindowsService();
    var launchOptions = LaunchOptions.Parse(args, configuration);
    launchOptions.Validate();
    var databaseRootPath = AppHostingEnvironmentExtensions.ResolveDatabaseRootPath(
        configuration,
        builder.Environment,
        isWindowsService);

    if (isWindowsService) builder.Host.UseWindowsService();

    var encryptionKeyResolver = new EncryptionKeyResolver(configuration, builder.Environment.EnvironmentName);
    var installed = isWindowsService || OperatingSystem.IsWindows() &&
        string.Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
            Path.GetDirectoryName(Path.GetDirectoryName(EncryptionKeyResolver.DefaultLocalKeyFilePath)),
            StringComparison.OrdinalIgnoreCase);
    var encryptionKey = encryptionKeyResolver.Resolve(installed);
    var allowedUsername = configuration["Authentication:AllowedUsername"]!;

    var useNegotiate = configuration.GetValue<bool>("Authentication:UseNegotiate");

    builder.AddPraxiomLogging();
    ProgramStartupExtensions.EnsureDatabaseRootPathExists(databaseRootPath);
    builder.ValidateStartupConfiguration(useNegotiate, allowedUsername);

    builder.Services.AddPraxiomSecurity(configuration, useNegotiate, allowedUsername);
    builder.Services.AddPraxiomPresentation(configuration);
    builder.Services.AddPraxiomApplicationServices(
        configuration,
        encryptionKey,
        databaseRootPath,
        launchOptions,
        allowedUsername);

    if (launchOptions.UseDemoDatabase)
        builder.ConfigureDemoDatabase(
            databaseRootPath,
            useEncryption: !string.IsNullOrWhiteSpace(encryptionKey),
            overwriteExisting: launchOptions.UseDemoDatabaseFromCommandLine);

    var app = builder.Build();
    var onlineBackupService = app.Services.GetRequiredService<IOnlineBackupService>();
    var onlineBackupOptions = app.Services.GetRequiredService<OnlineBackupOptions>();

    if (launchOptions.RunOnlineBackup)
    {
        // Scheduled-task mode exits after one backup attempt instead of starting the web host.
        var result = await onlineBackupService.TriggerBackupAsync("scheduled-task");
        Environment.ExitCode = result.Outcome == OnlineBackupOutcome.Failed ? 1 : 0;
        return;
    }

    await app.InitializeDatabaseAndLicenseAsync(launchOptions);

    app.RegisterPraxiomLifetimeEvents(onlineBackupService, onlineBackupOptions);
    app.ConfigurePraxiomPipeline(isWindowsService, useNegotiate);
    app.MapPraxiomEndpoints();

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
