using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class PdfDownloadTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    public async Task DownloadTherapyPdf_ShouldOpenPdfInNewTab()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        const string firstName = "Élodie QA";
        const string lastName = "D’Ángelo";
        var email = $"{seed}.pdf@example.test";
        var therapyDescription = $"Terapia PDF E2E {seed}";
        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1987, 2, 10));
        var description = string.Join("\n", Enumerable.Repeat("Indicazioni per la terapia", 100).Append(therapyDescription));
        await Fixture.SeedTherapiesAsync(patientId, [description]);

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Stampa" }))
            .ToBeVisibleAsync();

        var text = await PrintAndReadTherapyPdfAsync(page, "Élodie QA_D’Ángelo_", minimumPages: 2);
        Assert.Contains($"{FormatTitleCase(firstName)} {FormatTitleCase(lastName)}", text);
        Assert.Contains(therapyDescription, text);
        Assert.DoesNotContain("VERSIONEDIPROVA", string.Concat(text.Where(c => !char.IsWhiteSpace(c))));
        await NavigateToInteractivePageAsync(page, "/settings");
        await Expect(page.GetByTestId("license-status-value")).ToHaveTextAsync("Licenziato");
    }

    [Fact]
    public async Task PrintFailure_ShouldKeepSavedTherapyAndAllowRetryFromEdit()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var id = await Fixture.SeedPatientAsync("Anna", "Rossi", $"{seed}@example.test", new DateTime(1987, 2, 10));
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{id}/create-therapy");
        await using var scope = context;
        var description = $"Prescrizione {seed}";
        await FillTherapyDescriptionAsync(page, description);
        await page.Context.RouteAsync("**/pdf/therapy/**",
            route => route.FulfillAsync(new() { Status = 500, Body = "Errore PDF" }), new() { Times = 1 });
        var failed = await ClickPrintExpectPopupAsync(page);
        await Expect(failed.GetByText("Errore PDF")).ToBeVisibleAsync();
        await failed.CloseAsync();
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync(
            "Terapia salvata. Se il PDF non si apre in una nuova scheda, riprova con Stampa.");
        var saved = Assert.Single(Fixture.GetActiveTherapies(id));
        Assert.Equal($"/patient/{saved.Id}/edit-therapy/", new Uri(page.Url).AbsolutePath);
        var text = await PrintAndReadTherapyPdfAsync(page, "Anna_Rossi_");
        Assert.Contains(description, text);
        Assert.Equal(saved.Id, Assert.Single(Fixture.GetActiveTherapies(id)).Id);
    }
}
