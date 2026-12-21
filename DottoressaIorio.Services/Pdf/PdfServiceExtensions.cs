using Microsoft.Extensions.DependencyInjection;

namespace DottoressaIorio.Services.Pdf;

/// <summary>
/// Registers the services required for therapy PDF generation.
/// </summary>
public static class PdfServiceExtensions
{
    /// <summary>
    /// Adds the PDF HTML builder and request-scoped PDF service.
    /// </summary>
    public static IServiceCollection AddPdfServices(this IServiceCollection services)
    {
        services.AddSingleton<PdfHtmlBuilder>();
        services.AddSingleton(_ => PdfTemplates.Load());
        services.AddSingleton<PdfBrowser>();
        services.AddHostedService<PdfBrowserWarmup>();
        services.AddScoped<PdfService>();
        return services;
    }
}

/// <summary>Only the original template text is shared across requests.</summary>
public sealed record PdfTemplates(string Header, string Footer)
{
    internal static PdfTemplates Load()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "_pdf_therapy");
        return new PdfTemplates(File.ReadAllText(Path.Combine(root, "header.html")),
            File.ReadAllText(Path.Combine(root, "footer.html")));
    }
}
