using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class PdfSettingsTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    [Trait("Category", "E2E")]
    [Trait("Category", "E2ESmoke")]
    public async Task UpdatingSettings_ShouldBeReflectedInGeneratedPdfHeader()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var doctorName = $"Dott Test {seed}";
        var canceledDoctorName = $"Canceled {seed}";
        var phone = $"555{seed[..4]}";
        var email = $"pdf-settings-{seed}@example.test";
        var footerText = $"Footer PDF {seed}";

        var patientId = await Fixture.SeedPatientAsync($"PdfSetNome{seed}", $"PdfSetCognome{seed}",
            $"{seed}.pdfsettings@example.test", new DateTime(1987, 2, 10));
        var therapyDescription = $"PDF settings therapy {seed}";
        await Fixture.SeedTherapiesAsync(patientId, [therapyDescription]);

        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;
        await page.GetByTestId("settings-nav-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Impostazioni");

        var doctorNameInput = page.Locator("#DoctorName");
        var phoneInput = page.Locator("#Phone");
        var emailInput = page.Locator("#Email");
        var footerTextInput = page.Locator("#FooterText");
        var originalDoctorName = await doctorNameInput.InputValueAsync();

        await Expect(page.GetByTestId("license-status-value")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("license-status-value")).ToHaveTextAsync("Licenziato");
        await Expect(page.GetByText("Stato licenza", new PageGetByTextOptions { Exact = true })).ToHaveCountAsync(1);
        await Expect(page.GetByText("Limiti", new PageGetByTextOptions { Exact = true })).ToHaveCountAsync(0);
        await Expect(page.GetByText("Piè di pagina PDF", new PageGetByTextOptions { Exact = true })).ToBeVisibleAsync();
        await Expect(doctorNameInput).ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(phoneInput).ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(emailInput).ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(footerTextInput).ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(doctorNameInput).ToHaveClassAsync(new Regex("settings-readonly-field"));
        Assert.Equal("default", await doctorNameInput.EvaluateAsync<string>("element => getComputedStyle(element).cursor"));
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Modifica" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Modifica" }).ClickAsync();
        await Expect(doctorNameInput).Not.ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(footerTextInput).Not.ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Annulla" })).ToBeVisibleAsync();

        await FillBoundFieldAsync(doctorNameInput, canceledDoctorName);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Annulla" }).ClickAsync();
        await Expect(doctorNameInput).ToHaveAttributeAsync("readonly", string.Empty);
        Assert.Equal(originalDoctorName, await doctorNameInput.InputValueAsync());

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Modifica" }).ClickAsync();
        await Expect(doctorNameInput).Not.ToHaveAttributeAsync("readonly", string.Empty);
        await FillBoundFieldAsync(doctorNameInput, doctorName);
        await FillBoundFieldAsync(phoneInput, phone);
        await FillBoundFieldAsync(emailInput, email);
        await FillBoundFieldAsync(footerTextInput, footerText);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
        await Expect(page.GetByText("Impostazioni salvate.")).ToBeVisibleAsync();
        await Expect(doctorNameInput).ToHaveAttributeAsync("readonly", string.Empty);
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Modifica" })).ToBeVisibleAsync();

        await NavigateToInteractivePageAsync(page, $"/patient/{patientId}/");
        await Expect(page.GetByText(therapyDescription)).ToBeVisibleAsync();
        var pdfText = await PrintAndReadTherapyPdfAsync(page);
        Assert.Contains(doctorName, pdfText, StringComparison.Ordinal);
        Assert.Contains(phone, pdfText, StringComparison.Ordinal);
        Assert.Contains(email, pdfText, StringComparison.Ordinal);
        Assert.Contains(footerText, pdfText, StringComparison.Ordinal);
    }
}
