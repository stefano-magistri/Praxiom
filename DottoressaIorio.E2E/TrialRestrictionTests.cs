using DottoressaIorio.Services.Licensing;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
[Trait("Category", "E2E")]
public sealed class TrialRestrictionTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Theory]
    [InlineData(LicenseLaunchMode.TrialActive)]
    [InlineData(LicenseLaunchMode.TrialExpired)]
    public Task Trial_DirectCreationAndExistingRecords_RespectEffectiveStatus(LicenseLaunchMode mode) =>
        Fixture.WithTrialHostAsync(mode, async host =>
        {
            var expired = mode == LicenseLaunchMode.TrialExpired;
            var ids = await host.SeedPatientsAsync(Enumerable.Range(1, expired ? 1 : LicenseService.TrialPatientLimit)
                .Select(i => ("Trial", $"Example{i}", $"trial{i}@example.test", new DateTime(1980, 1, 1))));
            await host.SeedTherapyTemplatesAsync(Enumerable.Range(1, expired ? 1 : LicenseService.TrialTherapyTemplateLimit)
                .Select(i => ($"Template {i}", "Existing template")));
            var id = ids[0];
            await host.SeedTherapiesAsync(id, ["Original therapy"], new DateTime(2025, 1, 1));
            var initial = host.GetRecordCounts();
            var (context, page) = await NewAuthorizedPageAsync("/settings", host);
            await using var scope = context;
            await Expect(page.GetByTestId("license-status-value"))
                .ToHaveTextAsync(expired ? "Scaduto" : "Versione di prova attiva");
            await Expect(page.GetByText(LicenseService.TrialLimitsSummaryText, new() { Exact = true })).ToBeVisibleAsync();
            await Expect(page.Locator(".trial-shell-banner"))
                .ToContainTextAsync(expired ? LicenseService.TrialExpiredMessage : "Versione di prova attiva");

            await NavigateToInteractivePageAsync(page, "/create-patient");
            await FillBoundFieldAsync(page.Locator("#FirstName"), "Blocked");
            await FillBoundFieldAsync(page.Locator("#LastName"), "Patient");
            await FillBoundFieldAsync(page.Locator("#DateOfBirth"), "1990-01-01");
            await AssertBlockedAsync(LicenseService.TrialPatientLimitMessage);

            await NavigateToInteractivePageAsync(page, "/create-therapy-template");
            await FillBoundFieldAsync(page.Locator("#Title"), "Blocked template");
            await FillTemplateDescriptionAsync(page, "Synthetic template");
            await AssertBlockedAsync(LicenseService.TrialTherapyTemplateLimitMessage);

            await NavigateToInteractivePageAsync(page, $"/patient/{id}/");
            if (expired)
                await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Scrivi terapia" })).ToBeDisabledAsync();
            var text = await PrintAndReadTherapyPdfAsync(page);
            Assert.Contains("Original therapy", text);
            Assert.Contains("VERSIONEDIPROVA", string.Concat(text.Where(c => !char.IsWhiteSpace(c))));

            await NavigateToInteractivePageAsync(page, $"/patient/{id}/create-therapy");
            await FillTherapyDescriptionAsync(page, "New therapy");
            if (expired)
            {
                await Expect(page.GetByTestId("therapy-print-button")).ToBeDisabledAsync();
                await AssertBlockedAsync(LicenseService.TrialExpiredCreationMessage);
                await NavigateToInteractivePageAsync(page, $"/patient/{id}/");
            }
            else
            {
                await page.GetByTestId("therapy-save-button").ClickAsync();
                await page.WaitForURLAsync($"**/patient/{id}/");
                await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = "New therapy" })).ToBeVisibleAsync();
                Assert.Equal(initial.Therapies + 1, host.GetRecordCounts().Therapies);
            }

            // Expiry restricts creation. Existing records can still be viewed and edited.
            await Expect(page.GetByText("Original therapy", new() { Exact = true })).ToBeVisibleAsync();
            await NavigateToInteractivePageAsync(page, $"/patient/{id}/edit/");
            await FillBoundFieldAsync(page.Locator("#FirstName"), "Updated");
            await page.GetByRole(AriaRole.Button, new() { Name = "Salva" }).ClickAsync();
            await page.WaitForURLAsync($"**/patient/{id}/");
            await NavigateToInteractivePageAsync(page, $"/patient/{id}/edit/");
            await Expect(page.Locator("#FirstName")).ToHaveValueAsync("Updated");

            async Task AssertBlockedAsync(string limitMessage)
            {
                var form = page.Locator("form.needs-validation");
                var save = form.GetByRole(AriaRole.Button, new() { Name = "Salva" });
                if (expired)
                {
                    await Expect(save).ToBeDisabledAsync();
                    // Submit the valid form independently of its disabled button to exercise the Blazor handler.
                    await form.EvaluateAsync("form => form.requestSubmit()");
                }
                else
                    await save.ClickAsync();

                await Expect(form.GetByText(expired ? LicenseService.TrialExpiredCreationMessage : limitMessage,
                    new() { Exact = true })).ToBeVisibleAsync();
                Assert.Equal(initial, host.GetRecordCounts());
            }
        });
}
