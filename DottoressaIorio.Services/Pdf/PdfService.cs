using DottoressaIorio.Models;
using DottoressaIorio.Repositories;
using DottoressaIorio.Services.Licensing;
using Microsoft.Playwright;

namespace DottoressaIorio.Services.Pdf;

/// <summary>
/// Generates therapy PDFs by rendering HTML through Playwright Chromium.
/// </summary>
public class PdfService(PdfHtmlBuilder builder, IClinicSettingsRepository clinicSettingsRepository,
    ILicenseService licenseService, PdfBrowser pdfBrowser, PdfTemplates templates)
{
    /// <summary>
    /// Generates the printable therapy PDF for the supplied therapy.
    /// </summary>
    public async Task<byte[]> GenerateTherapyPdfAsync(Therapy therapy)
    {
        var (header, footer) = await BuildHeaderAndFooterAsync(therapy);
        var html = builder.BuildHtml(therapy);

        var browser = await pdfBrowser.GetAsync();
        await using var context = await browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.SetContentAsync(html);

        return await page.PdfAsync(new PagePdfOptions
        {
            Format = "A4",
            PrintBackground = true,
            Margin = new Margin
            {
                Top = "235px",
                Bottom = "60px",
                Left = "33px",
                Right = "33px"
            },
            DisplayHeaderFooter = true,
            HeaderTemplate = header,
            FooterTemplate = footer
        });
    }

    internal async Task<(string Header, string Footer)> BuildHeaderAndFooterAsync(Therapy therapy)
    {
        var settings = await clinicSettingsRepository.GetAsync();
        await licenseService.InitializeAsync();
        return (
            builder.BuildHeaderHtml(templates.Header, therapy, settings),
            builder.BuildFooterHtml(templates.Footer, therapy, settings, licenseService.IsTrial));
    }
}
