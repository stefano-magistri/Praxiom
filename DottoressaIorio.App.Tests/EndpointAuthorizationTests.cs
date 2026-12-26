using System.Security.Claims;
using System.Text.Encodings.Web;
using DottoressaIorio.App.Middleware;
using DottoressaIorio.Repositories;
using DottoressaIorio.Services.Patients;
using DottoressaIorio.Services.Pdf;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DottoressaIorio.App.Tests;

[Trait("Category", "Integration")]
public class EndpointAuthorizationTests
{
    private const string Allowed = @"DOMAIN\user";
    private const string Csv = "/patients/export-csv";
    private const string Pdf = "/pdf/therapy/42";

    [Fact]
    public void ProductionSettings_EnableNegotiate()
    {
        var settings = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.Production.json").Build();
        Assert.True(settings.GetValue<bool>("Authentication:UseNegotiate"));
    }

    [Theory]
    [InlineData(Csv, "Production", true, null, 401)]
    [InlineData(Pdf, "Production", true, null, 401)]
    [InlineData(Csv, "Production", true, @"domain\USER", 204)]
    [InlineData(Pdf, "Production", true, @"domain\USER", 204)]
    [InlineData(Csv, "Production", true, @"DOMAIN\other", 403)]
    [InlineData(Pdf, "Production", true, @"DOMAIN\other", 403)]
    [InlineData(Csv, "Development", true, null, 401)]
    [InlineData(Pdf, "Development", true, null, 401)]
    [InlineData(Csv, "Development", false, null, 204)]
    [InlineData(Pdf, "Development", false, null, 204)]
    [InlineData(Csv, "Azure", false, null, 204)]
    [InlineData(Pdf, "Azure", false, null, 204)]
    public Task PatientDownloads_RespectConfiguredAccess(
        string path, string environment, bool negotiate, string? username, int expectedStatus)
        => AssertAccessAsync(path, environment, negotiate, username, expectedStatus);

    [Theory]
    [InlineData(Csv)]
    [InlineData(Pdf)]
    public Task PatientDownloads_ChallengeUnauthenticatedMatchingIdentity(string path)
        => AssertAccessAsync(path, "Production", true, null, 401, unauthenticatedName: Allowed);

    private static async Task AssertAccessAsync(string path, string environment, bool negotiate,
        string? username, int expectedStatus, string? unauthenticatedName = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Logging.ClearProviders();
        builder.Configuration["Authentication:UseNegotiate"] = negotiate.ToString();
        builder.Configuration["Authentication:AllowedUsername"] = Allowed;
        var enabled = builder.Configuration.GetValue<bool>("Authentication:UseNegotiate");
        var allowed = builder.Configuration["Authentication:AllowedUsername"]!;
        builder.ValidateStartupConfiguration(enabled, allowed);
        builder.Services.AddDottoressaSecurity(builder.Configuration, enabled, allowed);
        builder.Services.AddAntiforgery();
        if (enabled)
        {
            // Keep the application's scheme and middleware, replacing only the OS handshake.
            builder.Services.PostConfigure<AuthenticationOptions>(options =>
                options.SchemeMap[NegotiateDefaults.AuthenticationScheme].HandlerType = typeof(TestHandler));
        }

        // Minimal API binding must recognise these parameters as services. Never open a database or render a PDF.
        builder.Services.AddScoped<PatientRepository>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<PatientTherapyRepository>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<PatientCsvExportService>(_ => throw new InvalidOperationException());
        builder.Services.AddScoped<PdfService>(_ => throw new InvalidOperationException());

        await using var app = builder.Build();
        app.ConfigureDottoressaPipeline(isWindowsService: false, enabled);
        app.MapDottoressaPatientExportEndpoints();
        app.MapDottoressaPdfEndpoints();
        // A 204 marks passage through authorization for the selected route, before handler dispatch.
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });

        await using var scope = app.Services.CreateAsyncScope();
        var request = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        request.Request.Scheme = "https";
        request.Request.Host = new HostString("localhost");
        request.Request.Method = HttpMethods.Get;
        request.Request.Path = path;
        request.Items[typeof(TestHandler)] = username;
        // Supply a name claim without an authentication ticket or authentication type.
        if (unauthenticatedName != null)
            request.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, unauthenticatedName)]));
        await ((IApplicationBuilder)app).Build()(request);

        var route = Assert.IsType<RouteEndpoint>(request.GetEndpoint());
        Assert.Equal(path == Csv ? Csv : "/pdf/therapy/{therapyId:int}/{displayName?}", route.RoutePattern.RawText);
        Assert.Equal(expectedStatus, request.Response.StatusCode);
    }

    private sealed class TestHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Context.Items[typeof(TestHandler)] is not string name)
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], Scheme.Name);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
