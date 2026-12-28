using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class PatientTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    private static async Task AssertFutureBirthDateRejectedAsync(IPage page)
    {
        await FillBoundFieldAsync(page.Locator("#DateOfBirth"), "2099-01-01");
        await page.GetByRole(AriaRole.Button, new() { Name = "Salva" }).ClickAsync();
        await Expect(page.Locator("#DateOfBirth-errors")).ToHaveTextAsync("La data di nascita non può essere futura.");
    }

    [Fact]
    [Trait("Category", "E2ESmoke")]
    public async Task AggiungiPaziente_ShouldCreateAndEditPatient()
    {
        var setup = await NewAuthorizedPageAsync();
        await using var context = setup.Context;
        var page = setup.Page;

        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"Nome{seed}";
        var lastName = $"Cognome{seed}";
        var email = $"{seed}@example.test";
        const string dateOfBirth = "1985-05-12";
        var placeOfBirth = $"Citta{seed}";
        var phone = $"333{Random.Shared.Next(100000, 999999)}";
        var notes = $"Note test {seed}";

        await page.GetByTestId("create-patient-page-link").ClickAsync();
        await Expect(page.Locator("#FirstName")).ToBeVisibleAsync();
        await Expect(page.Locator("#LastName")).ToBeVisibleAsync();
        await Expect(page.Locator("#DateOfBirth")).ToBeVisibleAsync();
        await Expect(page.Locator("#Email")).ToBeVisibleAsync();
        await Expect(page.Locator("#Title")).ToHaveCountAsync(0);
        await Expect(page.Locator("#PlaceOfBirth")).ToHaveCountAsync(0);
        await Expect(page.Locator("#GenderMale")).ToHaveCountAsync(0);
        await Expect(page.Locator("#PhoneNumber")).ToHaveCountAsync(0);
        await Expect(page.Locator("#Notes")).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Aggiungi altri dati" }).ClickAsync();
        await Expect(page.Locator("#Title")).ToBeVisibleAsync();
        await Expect(page.Locator("#PlaceOfBirth")).ToBeVisibleAsync();
        await Expect(page.Locator("#GenderMale")).ToBeVisibleAsync();
        await Expect(page.Locator("#PhoneNumber")).ToBeVisibleAsync();
        await Expect(page.Locator("#Notes")).ToBeVisibleAsync();

        var createFieldOrder = await GetPatientFieldOrderAsync(page);

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Nascondi altri dati" }).ClickAsync();
        await Expect(page.Locator("#Title")).ToHaveCountAsync(0);
        await Expect(page.Locator("#PlaceOfBirth")).ToHaveCountAsync(0);
        await Expect(page.Locator("#GenderMale")).ToHaveCountAsync(0);
        await Expect(page.Locator("#PhoneNumber")).ToHaveCountAsync(0);
        await Expect(page.Locator("#Notes")).ToHaveCountAsync(0);

        await FillBoundFieldAsync(page.Locator("#FirstName"), firstName);
        await FillBoundFieldAsync(page.Locator("#LastName"), lastName);
        await AssertFutureBirthDateRejectedAsync(page);
        await FillBoundFieldAsync(page.Locator("#DateOfBirth"), dateOfBirth);
        await FillBoundFieldAsync(page.Locator("#Email"), email);
        await SubmitCreatePatientFormAsync(page);

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Modifica" }).ClickAsync();
        await page.WaitForURLAsync("**/patient/*/edit/");
        await Expect(page.Locator("#FirstName")).ToBeVisibleAsync();

        var editFieldOrder = await GetPatientFieldOrderAsync(page);
        Assert.Equal(createFieldOrder, editFieldOrder);
        await AssertFutureBirthDateRejectedAsync(page);
        await FillBoundFieldAsync(page.Locator("#DateOfBirth"), dateOfBirth);

        await page.Locator("#Title").SelectOptionAsync(new SelectOptionValue { Label = "Dottoressa" });
        await FillBoundFieldAsync(page.Locator("#PlaceOfBirth"), placeOfBirth);
        await page.Locator("#GenderFemale").CheckAsync();
        await FillBoundFieldAsync(page.Locator("#PhoneNumber"), phone);
        await FillBoundFieldAsync(page.Locator("#Email"), email);
        await FillBoundFieldAsync(page.Locator("#Notes"), notes);
        await SubmitEditPatientFormAsync(page);

        await Expect(page.GetByTestId("patient-context-compact")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("patient-context-summary")).ToContainTextAsync($"{CalculateAge(new DateTime(1985, 5, 12))} anni");
        await Expect(page.GetByTestId("patient-context-summary")).ToContainTextAsync(placeOfBirth);
        await Expect(page.GetByText(notes)).ToHaveCountAsync(0);

        await page.GetByTestId("patient-context-toggle").ClickAsync();
        await Expect(page.GetByText(placeOfBirth)).ToBeVisibleAsync();
        await Expect(page.GetByText(notes)).ToBeVisibleAsync();
        await Expect(page.GetByTestId("patient-age")).ToHaveTextAsync($"{CalculateAge(new DateTime(1985, 5, 12))} anni");
    }

    [Fact]
    public async Task DuplicatePatient_ShouldRequireConfirmationAndAllowCancellation()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var name = $"Ada{seed}";
        var originalId = await Fixture.SeedPatientAsync(name, "Rossi", $"{seed}@example.test", new DateTime(1985, 5, 12));
        var before = Fixture.GetRecordCounts().Patients;
        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;

        async Task ReachWarningAsync()
        {
            await page.GetByTestId("create-patient-page-link").ClickAsync();
            await FillBoundFieldAsync(page.Locator("#FirstName"), name);
            await FillBoundFieldAsync(page.Locator("#LastName"), "Rossi");
            await FillBoundFieldAsync(page.Locator("#DateOfBirth"), "1985-05-12");
            await page.GetByRole(AriaRole.Button, new() { Name = "Salva" }).ClickAsync();
            await Expect(page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Il paziente giá esiste");
            Assert.Equal(before, Fixture.GetRecordCounts().Patients);
        }

        await ReachWarningAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Annulla" }).ClickAsync();
        await Expect(page.Locator("#search")).ToBeVisibleAsync();
        Assert.Equal(before, Fixture.GetRecordCounts().Patients);

        await ReachWarningAsync();
        // Only this deliberate second save should insert a namesake.
        await SubmitCreatePatientFormAsync(page);
        Assert.Equal(before + 1, Fixture.GetRecordCounts().Patients);
        Assert.NotEqual($"/patient/{originalId}", new Uri(page.Url).AbsolutePath.TrimEnd('/'));
        await NavigateToInteractivePageAsync(page, "/");
        await FillLiveFieldAsync(page.Locator("#search"), name);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = name })).ToHaveCountAsync(2);
    }

    [Fact]
    public async Task EditPatient_ShouldDiscardCancelledChangesAndPersistClearedOptionalFields()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var email = $"{seed}@example.test";
        var id = await Fixture.SeedPatientAsync(new DottoressaIorio.Models.Patient
        {
            FirstName = $"Anna{seed}", LastName = "Verdi", DateOfBirth = new DateTime(1984, 1, 1),
            Email = email, Notes = "Nota iniziale", PhoneNumber = "3331234567"
        });
        var path = $"/patient/{id}/edit/";
        var (context, page) = await NewAuthorizedPageAsync(path);
        await using var scope = context;
        await FillBoundFieldAsync(page.Locator("#LastName"), "Modificato");
        await FillBoundFieldAsync(page.Locator("#Email"), "");
        await page.GetByRole(AriaRole.Link, new() { Name = "Annulla" }).ClickAsync();
        await Expect(page.GetByTestId("patient-context-compact")).ToBeVisibleAsync();

        await NavigateToInteractivePageAsync(page, path);
        await Expect(page.Locator("#LastName")).ToHaveValueAsync("Verdi");
        await Expect(page.Locator("#Email")).ToHaveValueAsync(email);
        await Expect(page.Locator("#PhoneNumber")).ToHaveValueAsync("3331234567");
        await Expect(page.Locator("#Notes")).ToHaveValueAsync("Nota iniziale");
        string[] fields = ["#Email", "#PhoneNumber", "#Notes"];
        foreach (var field in fields)
            await FillBoundFieldAsync(page.Locator(field), "");
        await SubmitEditPatientFormAsync(page);

        await NavigateToInteractivePageAsync(page, path);
        foreach (var field in fields)
            await Expect(page.Locator(field)).ToHaveValueAsync("");
        await Expect(page.Locator("#LastName")).ToHaveValueAsync("Verdi");
    }

    [Fact]
    public async Task DeletePatient_ShouldRemovePatientFromIndex()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"DelNome{seed}";
        var lastName = $"DelCognome{seed}";
        var email = $"{seed}.del@example.test";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1982, 2, 2));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi paziente");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();

        // Wait for the app-side navigation after SaveAsync completes.
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Pazienti");
        await Expect(page.Locator("#search")).ToBeVisibleAsync();

        await FillLiveFieldAsync(page.Locator("#search"), firstName);
        await Expect(page.GetByText("Nessun paziente trovato.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task DeletePatient_FromIndexAction_ShouldRemovePatient()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"IdxDelNome{seed}";
        var lastName = $"IdxDelCognome{seed}";
        var email = $"{seed}.idxdel@example.test";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1984, 4, 4));

        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;

        await FillLiveFieldAsync(page.Locator("#search"), firstName);
        var row = page.GetByRole(AriaRole.Row).Filter(new() { Has = page.Locator($"a[href='/patient/{patientId}/']") });
        await row.GetByRole(AriaRole.Button, new() { Name = "Elimina" }).ClickAsync();

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi paziente");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Pazienti");
        await FillLiveFieldAsync(page.Locator("#search"), firstName);
        await Expect(page.GetByText("Nessun paziente trovato.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task DeletePatient_Cancel_ShouldReturnToPatientPage()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"CancelNome{seed}";
        var lastName = $"CancelCognome{seed}";
        var email = $"{seed}.cancel@example.test";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1983, 3, 3));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi paziente");
        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Annulla" }).ClickAsync();

        await page.WaitForURLAsync("**/patient/*/");
        await Expect(page.Locator(".patient-context-card")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Modifica" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task DeletePatient_WithTherapies_ShouldRemovePatientFromIndex()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"TherDelNome{seed}";
        var lastName = $"TherDelCognome{seed}";
        var email = $"{seed}.therdel@example.test";
        var therapyDescription = $"Therapy before delete {seed}";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1981, 1, 1));
        await Fixture.SeedTherapiesAsync(patientId, [therapyDescription]);
        var therapy = Assert.Single(Fixture.GetActiveTherapies(patientId));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = therapyDescription })
            .GetByRole(AriaRole.Button, new() { Name = "Stampa" }))
            .ToBeVisibleAsync();
        await Expect(page.Locator("table tbody tr")).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi paziente");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Pazienti");
        await FillLiveFieldAsync(page.Locator("#search"), firstName);
        await Expect(page.GetByText("Nessun paziente trovato.")).ToBeVisibleAsync();
        var pdf = await context.APIRequest.GetAsync($"/pdf/therapy/{therapy.Id}");
        Assert.Equal(404, pdf.Status);
        var csv = await context.APIRequest.GetAsync($"/patients/export-csv?search={firstName}");
        Assert.Equal(200, csv.Status);
        Assert.StartsWith("text/csv", csv.Headers["content-type"]);
        var content = await csv.TextAsync();
        var lines = content.TrimEnd().ReplaceLineEndings("\n").Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Nome;Cognome;", lines[2]);
        Assert.DoesNotContain(firstName, content);
        Assert.DoesNotContain(therapyDescription, content);
    }

    [Fact]
    public async Task DeletePatient_WithMultipleTherapies_ShouldRemovePatientFromIndex()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"TherMultiNome{seed}";
        var lastName = $"TherMultiCognome{seed}";
        var email = $"{seed}.thermulti@example.test";
        var therapyDescription1 = $"Therapy before delete A {seed}";
        var therapyDescription2 = $"Therapy before delete B {seed}";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1981, 1, 1));
        await Fixture.SeedTherapiesAsync(patientId, [therapyDescription1, therapyDescription2]);

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = therapyDescription1 })
            .GetByRole(AriaRole.Button, new() { Name = "Stampa" }))
            .ToBeVisibleAsync();
        await Expect(page.Locator("table tbody tr")).ToHaveCountAsync(2);

        await page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi paziente");
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Pazienti");
        await FillLiveFieldAsync(page.Locator("#search"), firstName);
        await Expect(page.GetByText("Nessun paziente trovato.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task EditPatient_WithoutChanges_ShouldReturnToPatientDetail()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstName = $"IdemNome{seed}";
        var lastName = $"IdemCognome{seed}";
        var email = $"{seed}.idem@example.test";

        var patientId = await Fixture.SeedPatientAsync(firstName, lastName, email, new DateTime(1989, 9, 9));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/edit/");
        await using var scope = context;

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica paziente");

        await SubmitEditPatientFormAsync(page);

        await Expect(page.GetByTestId("page-heading"))
            .ToHaveTextAsync($"{FormatTitleCase(firstName)} {FormatTitleCase(lastName)}");
        await Expect(page.GetByTestId("patient-context-compact")).ToBeVisibleAsync();
        await Expect(page.Locator(".patient-context-card")).Not.ToContainTextAsync(email);
        await page.GetByTestId("patient-context-toggle").ClickAsync();
        await Expect(page.Locator(".patient-context-card")).ToContainTextAsync(email);
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Modifica" })).ToBeVisibleAsync();
    }

    private static int CalculateAge(DateTime dateOfBirth)
    {
        var today = DateTime.Today;
        var age = today.Year - dateOfBirth.Year;
        if (dateOfBirth.Date > today.AddYears(-age))
        {
            age--;
        }

        return age;
    }

    private static Task<string[]> GetPatientFieldOrderAsync(IPage page)
    {
        return page.Locator("form.needs-validation [id]").EvaluateAllAsync<string[]>(
            @"nodes => nodes
                .map(node => node.id)
                .filter(id => ['FirstName', 'LastName', 'DateOfBirth', 'Email', 'Title', 'PlaceOfBirth', 'GenderMale', 'PhoneNumber', 'Notes'].includes(id))");
    }
}
