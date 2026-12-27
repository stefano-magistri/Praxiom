using DottoressaIorio.Repositories;
using DottoressaIorio.Services.Pdf;
using Microsoft.Net.Http.Headers;

namespace DottoressaIorio.App.Middleware;

public static class PdfEndpointsExtensions
{
    public static WebApplication MapDottoressaPdfEndpoints(this WebApplication app)
    {
        app.MapGet("/pdf/therapy/{therapyId:int}/{displayName?}", async (
            int therapyId,
            PatientTherapyRepository therapyRepository,
            PatientRepository patientRepository,
            PdfService pdfService,
            HttpContext httpContext) =>
        {
            var therapy = await therapyRepository.GetByIdAsync(therapyId);
            if (therapy is null)
            {
                return Results.NotFound();
            }

            var patient = await patientRepository.GetByIdAsync(therapy.PatientId);
            if (patient is null)
            {
                return Results.NotFound();
            }

            therapy.Patient = patient;

            var pdfBytes = await pdfService.GenerateTherapyPdfAsync(therapy);
            var filename =
                $"{patient.FirstName}_{patient.LastName}_{therapy.CreatedDate:yy_MM_dd}_{DateTime.Now.ToFileTimeUtc()}.pdf";
            httpContext.Response.GetTypedHeaders().ContentDisposition = InlinePdfDisposition(filename);

            return Results.File(pdfBytes, "application/pdf");
        }).RequireAuthorization("SpecificUserOnly");

        return app;
    }

    internal static ContentDispositionHeaderValue InlinePdfDisposition(string filename)
    {
        // Apply the same Windows filename rules on every host, including Linux.
        var safeName = new string(filename.Select(c =>
            char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray());
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(safeName);
        return disposition;
    }
}

