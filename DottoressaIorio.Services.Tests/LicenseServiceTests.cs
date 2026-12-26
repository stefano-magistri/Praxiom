using System.Security.Cryptography;
using DottoressaIorio.Data;
using DottoressaIorio.Models;
using DottoressaIorio.Repositories;
using DottoressaIorio.Services.Licensing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;

namespace DottoressaIorio.Services.Tests;

public class LicenseServiceTests
{
    [Fact]
    public async Task TrialIsCreatedAutomaticallyWhenNoLicenseExists()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
        var service = CreateLicenseService(fixture, timeProvider, LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await service.InitializeAsync();

        Assert.True(service.IsTrial);
        Assert.False(service.IsTrialExpired);
        Assert.Equal(new DateTime(2026, 3, 17, 12, 0, 0), service.TrialExpiresUtc);

        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        Assert.Equal(new DateTime(2026, 3, 10, 12, 0, 0), settings.TrialStartUtc);
    }

    [Fact]
    public async Task TrialExpiresAfter7Days()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = new DateTime(2026, 3, 1, 12, 0, 0);
        await fixture.ClinicSettingsRepository.SaveAsync(settings);

        var service = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 8, 12, 0, 1, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await service.InitializeAsync();

        Assert.True(service.IsTrialExpired);
    }

    [Fact]
    public async Task TrialStillValidWithin7Days()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = new DateTime(2026, 3, 1, 12, 0, 0);
        await fixture.ClinicSettingsRepository.SaveAsync(settings);

        var service = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 8, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await service.InitializeAsync();

        Assert.True(service.IsTrial);
        Assert.False(service.IsTrialExpired);
    }

    [Fact]
    public async Task RemainingTrialDays_AreCalculatedWithoutGoingNegative()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = new DateTime(2026, 3, 1, 12, 0, 0);
        await fixture.ClinicSettingsRepository.SaveAsync(settings);

        var activeService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 6, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await activeService.InitializeAsync();

        Assert.Equal(2, activeService.RemainingTrialDays);

        var expiredService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 9, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await expiredService.InitializeAsync();

        Assert.Equal(0, expiredService.RemainingTrialDays);
    }

    [Fact]
    public async Task StatusTransitions_AreReportedCorrectly()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var licensedService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Valid(new LicensePayload(LocalLicenseDefaults.ProductName, "machine", @"HOST\doctor")));

        await licensedService.InitializeAsync();

        Assert.True(licensedService.IsLicensed);
        Assert.Equal("Licenziato", licensedService.StatusLabel);

        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = new DateTime(2026, 3, 5, 12, 0, 0);
        await fixture.ClinicSettingsRepository.SaveAsync(settings);

        var activeTrialService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await activeTrialService.InitializeAsync();

        Assert.True(activeTrialService.IsTrial);
        Assert.Equal("Versione di prova", activeTrialService.StatusLabel);

        var expiredTrialService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 13, 12, 0, 1, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        await expiredTrialService.InitializeAsync();

        Assert.True(expiredTrialService.IsTrialExpired);
        Assert.Equal("Scaduto", expiredTrialService.StatusLabel);
    }

    [Fact]
    public async Task PatientLimitBlocksCreationWhenAtLeast10DuringTrial()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        for (var i = 0; i < 10; i++)
        {
            await fixture.PatientRepository.AddAsync(new Patient
            {
                FirstName = $"Mario{i}",
                LastName = "Rossi",
                DateOfBirth = new DateTime(1990, 1, 1)
            });
        }

        await fixture.Context.SaveChangesAsync();
        var service = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        var message = await service.GetPatientCreationBlockMessageAsync();

        Assert.Equal(LicenseService.TrialPatientLimitMessage, message);
    }

    [Fact]
    public async Task TherapyTemplateLimitBlocksCreationWhenAtLeast10DuringTrial()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        for (var i = 0; i < 10; i++)
        {
            await fixture.TherapyTemplateRepository.AddAsync(new TherapyTemplate
            {
                Title = $"Template {i}",
                Description = "Descrizione"
            });
        }

        await fixture.Context.SaveChangesAsync();
        var service = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        var message = await service.GetTherapyTemplateCreationBlockMessageAsync();

        Assert.Equal(LicenseService.TrialTherapyTemplateLimitMessage, message);
    }

    [Fact]
    public async Task LimitsMessagingConditions_AreDerivableFromServiceState()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var activeTrialService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile),
            LicenseLaunchMode.TrialActive);

        await activeTrialService.InitializeAsync();

        Assert.Null(await activeTrialService.GetPatientCreationBlockMessageAsync());
        Assert.Null(await activeTrialService.GetTherapyTemplateCreationBlockMessageAsync());

        var expiredTrialService = CreateLicenseService(
            fixture,
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile),
            LicenseLaunchMode.TrialExpired);

        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await expiredTrialService.GetPatientCreationBlockMessageAsync());
        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await expiredTrialService.GetTherapyTemplateCreationBlockMessageAsync());
        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await expiredTrialService.GetTherapyCreationBlockMessageAsync());
    }

    [Fact]
    public async Task LaunchModeTrialActive_ForcesTrialWithoutLicenseFile()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
        var service = CreateLicenseService(
            fixture,
            clock,
            LicenseValidationResult.Valid(new LicensePayload(LocalLicenseDefaults.ProductName, "machine", @"HOST\doctor")),
            LicenseLaunchMode.TrialActive);

        await service.InitializeAsync();

        Assert.True(service.IsTrial);
        Assert.False(service.IsTrialExpired);
        Assert.False(service.IsLicensed);

        clock.UtcNow = clock.UtcNow.AddDays(LicenseService.TrialDurationDays + 1);
        Assert.False(service.IsTrialExpired);
        Assert.Equal(LicenseService.TrialDurationDays, service.RemainingTrialDays);
        Assert.Null(await service.GetTherapyCreationBlockMessageAsync());
    }

    [Fact]
    public async Task LaunchModeTrialExpired_ForcesExpiredTrialWithoutLicenseFile()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));
        var service = CreateLicenseService(
            fixture,
            clock,
            LicenseValidationResult.Valid(new LicensePayload(LocalLicenseDefaults.ProductName, "machine", @"HOST\doctor")),
            LicenseLaunchMode.TrialExpired);

        await service.InitializeAsync();

        Assert.True(service.IsTrial);
        Assert.True(service.IsTrialExpired);
        Assert.False(service.IsLicensed);

        clock.UtcNow = clock.UtcNow.AddDays(-2);
        Assert.True(service.IsTrialExpired);
        Assert.Equal(0, service.RemainingTrialDays);
        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await service.GetTherapyCreationBlockMessageAsync());
    }

    [Fact]
    public async Task DevelopmentWithoutLaunchOverride_BypassesLicenseAndTrial()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var localLicenseService = new Mock<ILocalLicenseService>(MockBehavior.Strict);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:AllowedUsername"] = @"HOST\\doctor"
            })
            .Build();
        var hostEnvironment = new Mock<IHostEnvironment>();
        hostEnvironment.Setup(x => x.EnvironmentName).Returns(Environments.Development);

        var service = new LicenseService(
            localLicenseService.Object,
            fixture.ClinicSettingsRepository,
            fixture.PatientRepository,
            fixture.TherapyTemplateRepository,
            configuration,
            hostEnvironment.Object,
            new LicenseLaunchOverride(),
            new FakeTimeProvider(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero)));

        await service.InitializeAsync();

        Assert.True(service.IsLicensed);
        Assert.False(service.IsTrial);
        Assert.False(service.IsTrialExpired);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(-1, false, 1)]
    [InlineData(0, false, 0)]
    [InlineData(1, true, 0)]
    public async Task TrialBoundary_UsesUtcTicksAndBlocksOnlyAfterExpiry(int ticks, bool expired, int days)
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var expiry = start.AddDays(LicenseService.TrialDurationDays);
        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = start.UtcDateTime;
        await fixture.ClinicSettingsRepository.SaveAsync(settings);
        var service = CreateLicenseService(fixture, new FakeTimeProvider(expiry.AddTicks(ticks)),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        var expected = expired ? LicenseService.TrialExpiredCreationMessage : null;
        Assert.Equal(expected, await service.GetPatientCreationBlockMessageAsync());
        Assert.Equal(expected, await service.GetTherapyTemplateCreationBlockMessageAsync());
        Assert.Equal(expected, await service.GetTherapyCreationBlockMessageAsync());
        Assert.Equal(expiry.UtcDateTime, service.TrialExpiresUtc);
        Assert.Equal(expired, service.IsTrialExpired);
        Assert.Equal(days, service.RemainingTrialDays);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData("patient")]
    [InlineData("template")]
    [InlineData("therapy")]
    public async Task OpenSession_CreationAfterTrialExpiry_IsBlocked(string operation)
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var settings = await fixture.ClinicSettingsRepository.GetAsync();
        settings.TrialStartUtc = start.UtcDateTime;
        await fixture.ClinicSettingsRepository.SaveAsync(settings);
        var expiry = start.AddDays(LicenseService.TrialDurationDays);
        var clock = new FakeTimeProvider(expiry.AddSeconds(-1));
        var service = CreateLicenseService(fixture, clock,
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));
        Func<Task<string?>> check = operation switch
        {
            "patient" => () => service.GetPatientCreationBlockMessageAsync(),
            "template" => () => service.GetTherapyTemplateCreationBlockMessageAsync(),
            "therapy" => () => service.GetTherapyCreationBlockMessageAsync(),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        Assert.Null(await check());
        Assert.Equal(expiry.UtcDateTime, service.TrialExpiresUtc);
        clock.UtcNow = expiry.AddTicks(-1);
        Assert.Null(await check());
        Assert.Equal(1, service.RemainingTrialDays);
        clock.UtcNow = expiry;
        Assert.Null(await check());
        Assert.False(service.IsTrialExpired);
        Assert.Equal(0, service.RemainingTrialDays);
        clock.UtcNow = expiry.AddTicks(1);
        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await check());
        clock.UtcNow = expiry.AddSeconds(1);
        await service.InitializeAsync();
        Assert.Equal(start.UtcDateTime, (await fixture.ClinicSettingsRepository.GetAsync()).TrialStartUtc);
        Assert.Equal(LicenseService.TrialExpiredCreationMessage, await check());
        Assert.True(service.IsTrialExpired);
        Assert.Equal(0, service.RemainingTrialDays);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatusReads_ReflectElapsedTimeWithoutRevalidatingOrReloadingSettings(bool licensed)
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        const string username = @"TEST\doctor";
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);
        var validator = new Mock<ILocalLicenseService>(MockBehavior.Strict);
        validator.Setup(v => v.ValidateCurrentLicense(username)).Returns(licensed
            ? LicenseValidationResult.Valid(new LicensePayload(LocalLicenseDefaults.ProductName, "test-machine", username))
            : LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));
        var settings = new Mock<IClinicSettingsRepository>(MockBehavior.Strict);
        settings.Setup(s => s.GetAsync()).ReturnsAsync(new ClinicSettings { TrialStartUtc = start.UtcDateTime });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:AllowedUsername"] = username
        }).Build();
        var service = new LicenseService(validator.Object, settings.Object, fixture.PatientRepository,
            fixture.TherapyTemplateRepository, config, Mock.Of<IHostEnvironment>(h => h.EnvironmentName == Environments.Production),
            new LicenseLaunchOverride(), clock);

        await service.InitializeAsync();
        Assert.Equal(licensed ? null : LicenseService.TrialDurationDays, service.RemainingTrialDays);
        clock.UtcNow = start.AddDays(2).AddHours(1);
        Assert.Equal(licensed ? null : LicenseService.TrialDurationDays - 2, service.RemainingTrialDays);
        Assert.Equal(licensed ? "Licenziato" : "Versione di prova", service.StatusLabel);

        // Read status before any reinitialisation or creation check can refresh it.
        clock.UtcNow = start.AddDays(LicenseService.TrialDurationDays).AddTicks(1);
        Assert.Equal(licensed ? "Licenziato" : "Scaduto", service.StatusLabel);
        Assert.Equal(!licensed, service.IsTrialExpired);
        Assert.Equal(licensed ? null : 0, service.RemainingTrialDays);
        Assert.Equal(licensed, service.IsLicensed);
        await service.InitializeAsync();
        var block = licensed ? null : LicenseService.TrialExpiredCreationMessage;
        Assert.Equal(block, await service.GetPatientCreationBlockMessageAsync());
        Assert.Equal(block, await service.GetTherapyTemplateCreationBlockMessageAsync());
        Assert.Equal(block, await service.GetTherapyCreationBlockMessageAsync());
        validator.Verify(v => v.ValidateCurrentLicense(username), Times.Once);
        settings.Verify(s => s.GetAsync(), licensed ? Times.Never() : Times.Once());
        settings.Verify(s => s.SaveAsync(It.IsAny<ClinicSettings>()), Times.Never);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task TrialLimits_CountOnlyActiveRecordsAndReleaseCapacityIndependently()
    {
        await using var fixture = await TestDbFixture.CreateAsync();
        var db = fixture.Context;
        var patients = Enumerable.Range(1, LicenseService.TrialPatientLimit + 1)
            .Select(i => new Patient { FirstName = $"Trial{i}", LastName = "Example",
                DateOfBirth = new DateTime(1990, 1, 1) }).ToArray();
        var templates = Enumerable.Range(1, LicenseService.TrialTherapyTemplateLimit + 1)
            .Select(i => new TherapyTemplate { Title = $"Trial {i}", Description = "Example" }).ToArray();
        db.AddRange(patients);
        db.AddRange(templates);
        await db.SaveChangesAsync();
        var service = CreateLicenseService(fixture, new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            LicenseValidationResult.Invalid(LicenseValidationFailure.MissingLicenseFile));

        Assert.Equal(LicenseService.TrialPatientLimitMessage, await service.GetPatientCreationBlockMessageAsync());
        Assert.Equal(LicenseService.TrialTherapyTemplateLimitMessage, await service.GetTherapyTemplateCreationBlockMessageAsync());
        Assert.Null(await service.GetTherapyCreationBlockMessageAsync());
        patients[0].Deleted = templates[0].Deleted = true;
        await db.SaveChangesAsync();
        Assert.Equal(LicenseService.TrialPatientLimitMessage, await service.GetPatientCreationBlockMessageAsync());
        Assert.Equal(LicenseService.TrialTherapyTemplateLimitMessage, await service.GetTherapyTemplateCreationBlockMessageAsync());
        patients[1].Deleted = true;
        await db.SaveChangesAsync();
        Assert.Null(await service.GetPatientCreationBlockMessageAsync());
        Assert.Equal(LicenseService.TrialTherapyTemplateLimitMessage, await service.GetTherapyTemplateCreationBlockMessageAsync());
        templates[1].Deleted = true;
        await db.SaveChangesAsync();
        Assert.Null(await service.GetTherapyTemplateCreationBlockMessageAsync());
        Assert.Equal(patients.Length, await db.Patients.IgnoreQueryFilters().CountAsync());
        Assert.Equal(templates.Length, await db.TherapyTemplates.IgnoreQueryFilters().CountAsync());
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Production_SignedActivationAcrossRestarts_PreservesOriginalTrial(bool expired)
    {
        const string username = @"TEST\doctor";
        const string machine = "trial-machine";
        var start = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(start);
        using var rsa = RSA.Create(2048);
        var root = Directory.CreateTempSubdirectory("Praxiom.License-");
        try
        {
            var path = Path.Combine(root.FullName, "license.dat");
            var connection = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(root.FullName, "trial.db"), Pooling = false
            };
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:AllowedUsername"] = username,
                ["LocalLicense:LicensePath"] = path,
                ["LocalLicense:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem()
            }).Build();

            async Task RestartAsync(bool licensed, bool trialExpired)
            {
                await using var provider = new ServiceCollection().AddLogging()
                    .AddSingleton<IConfiguration>(config)
                    .AddSingleton(Mock.Of<IHostEnvironment>(e => e.EnvironmentName == Environments.Production))
                    .AddDbContext<ApplicationDbContext>(o => o.UseSqlite(connection.ToString()))
                    .AddDottoressaRepositories().AddLocalLicenseServices(config)
                    .AddSingleton<IMachineIdProvider>(new LocalLicenseServiceTests.FakeMachineIdProvider(machine))
                    .AddSingleton<TimeProvider>(clock).BuildServiceProvider(validateScopes: true);
                await using var scope = provider.CreateAsyncScope();
                var services = scope.ServiceProvider;
                Assert.True(services.GetRequiredService<IHostEnvironment>().IsProduction());
                Assert.Equal(LicenseLaunchMode.None, services.GetRequiredService<LicenseLaunchOverride>().Mode);
                Assert.IsType<LocalLicenseService>(services.GetRequiredService<ILocalLicenseService>());
                Assert.Equal(path, services.GetRequiredService<LocalLicenseSettings>().LicensePath);
                var db = services.GetRequiredService<ApplicationDbContext>();
                await db.Database.MigrateAsync();
                var license = services.GetRequiredService<ILicenseService>();
                await license.InitializeAsync();
                await license.InitializeAsync();
                Assert.Equal(licensed, license.IsLicensed);
                Assert.Equal(!licensed, license.IsTrial);
                Assert.Equal(trialExpired, license.IsTrialExpired);
                Assert.Equal(licensed ? "Licenziato" : trialExpired ? "Scaduto" : "Versione di prova", license.StatusLabel);
                Assert.Equal(start.UtcDateTime, (await db.ClinicSettings.AsNoTracking().SingleAsync()).TrialStartUtc);
                Assert.Equal(licensed ? null : start.AddDays(LicenseService.TrialDurationDays).UtcDateTime,
                    license.TrialExpiresUtc);
                var block = trialExpired ? LicenseService.TrialExpiredCreationMessage : null;
                Assert.Equal(block, await license.GetTherapyCreationBlockMessageAsync());
                Assert.Equal(block, await license.GetPatientCreationBlockMessageAsync());
                Assert.Equal(block, await license.GetTherapyTemplateCreationBlockMessageAsync());
            }

            await RestartAsync(false, false);
            clock.UtcNow = start.AddDays(expired ? LicenseService.TrialDurationDays + 1 : 1);
            await File.WriteAllTextAsync(path, "malformed");
            await RestartAsync(false, expired);
            var token = LocalLicenseServiceTests.CreateToken(rsa, machine, username);
            await File.WriteAllTextAsync(path, token);
            await RestartAsync(true, false);
            clock.UtcNow = clock.UtcNow.AddDays(1);
            await RestartAsync(true, false);
            await File.WriteAllTextAsync(path, LocalLicenseServiceTests.CreateToken(rsa, "another-machine", username));
            await RestartAsync(false, expired);
            await File.WriteAllTextAsync(path, LocalLicenseServiceTests.CreateToken(rsa, machine, @"TEST\other"));
            await RestartAsync(false, expired);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static LicenseService CreateLicenseService(
        TestDbFixture fixture,
        TimeProvider timeProvider,
        LicenseValidationResult validationResult,
        LicenseLaunchMode launchMode = LicenseLaunchMode.None)
    {
        var localLicenseService = new Mock<ILocalLicenseService>();
        localLicenseService
            .Setup(x => x.ValidateCurrentLicense(It.IsAny<string>()))
            .Returns(validationResult);

        var settings = new Dictionary<string, string?>
        {
            ["Authentication:AllowedUsername"] = @"HOST\\doctor"
        };

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var hostEnvironment = new Mock<IHostEnvironment>();
        hostEnvironment.Setup(x => x.EnvironmentName).Returns(Environments.Production);

        return new LicenseService(
            localLicenseService.Object,
            fixture.ClinicSettingsRepository,
            fixture.PatientRepository,
            fixture.TherapyTemplateRepository,
            configuration,
            hostEnvironment.Object,
            new LicenseLaunchOverride { Mode = launchMode },
            timeProvider);
    }

    private sealed class TestDbFixture : IAsyncDisposable
    {
        private readonly SqliteConnection connection;

        private TestDbFixture(SqliteConnection connection, ApplicationDbContext context)
        {
            this.connection = connection;
            Context = context;
            ClinicSettingsRepository = new ClinicSettingsRepository(context);
            PatientRepository = new PatientRepository(context);
            TherapyTemplateRepository = new TherapyTemplateRepository(context);
        }

        public ApplicationDbContext Context { get; }
        public ClinicSettingsRepository ClinicSettingsRepository { get; }
        public PatientRepository PatientRepository { get; }
        public TherapyTemplateRepository TherapyTemplateRepository { get; }

        public static async Task<TestDbFixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlite(connection)
                .Options;

            var context = new ApplicationDbContext(options);
            await context.Database.EnsureCreatedAsync();
            return new TestDbFixture(connection, context);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow()
        {
            return UtcNow;
        }
    }
}
