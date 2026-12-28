using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class TherapyManagementTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    public async Task UnsavedTherapy_ShouldProtectSidebarTabCloseAndBackNavigation()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientId = await Fixture.SeedPatientAsync("Anna", seed, $"{seed}@example.test", DateTime.Today.AddMonths(-18));
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;
        // Returning browsers can still have the older, unversioned editor script cached.
        await Expect(page.Locator("script[src*='js/site.js']")).ToHaveAttributeAsync(
            "src", new System.Text.RegularExpressions.Regex(@"js/site\.js\?v=.+"));
        var write = page.GetByRole(AriaRole.Link, new() { Name = "Scrivi terapia" });
        await Expect(page.GetByTestId("patient-context-summary")).ToContainTextAsync("1 anno");
        await write.ClickAsync();
        var editor = page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox);
        await page.GetByTestId("therapy-save-button").ClickAsync();
        var errors = page.Locator("#Description-errors");
        await Expect(errors).ToHaveTextAsync("La descrizione è richiesta.");
        await editor.ClickAsync();
        await editor.PressAsync("Control+b");
        await page.Keyboard.InsertTextAsync("Bozza");
        await Expect(errors).ToBeEmptyAsync();
        await Expect(editor).ToBeFocusedAsync();
        await page.Keyboard.InsertTextAsync(" terapia");
        await Expect(editor.Locator("strong")).ToHaveTextAsync("Bozza terapia");

        await HandleNavigationDialogAsync(page, () => page.GetByTestId("guide-nav-link").ClickAsync(), discard: false);
        await Expect(editor).ToHaveTextAsync("Bozza terapia");
        await HandleNavigationDialogAsync(page, () => page.CloseAsync(new() { RunBeforeUnload = true }),
            discard: false, type: "beforeunload");
        await Expect(editor).ToHaveTextAsync("Bozza terapia");
        await HandleNavigationDialogAsync(page, () => page.EvaluateAsync("history.back()"), discard: true);
        await Expect(write).ToBeVisibleAsync();
        Assert.Empty(Fixture.GetActiveTherapies(patientId));

        // Reverting to the original empty content must not block normal cancellation.
        await write.ClickAsync();
        await editor.ClickAsync();
        await page.Keyboard.InsertTextAsync("Provvisorio");
        await editor.PressAsync("Control+a");
        await editor.PressAsync("Backspace");
        await page.GetByRole(AriaRole.Link, new() { Name = "Annulla" }).ClickAsync();
        await Expect(write).ToBeVisibleAsync();
    }

    [Fact]
    public async Task EditTherapy_ShouldRejectFormattingOnlyAndDiscardChangesOnlyOnConfirmation()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientId = await Fixture.SeedPatientAsync("Ada", seed, $"{seed}@example.test", new DateTime(1980, 2, 1));
        await Fixture.SeedTherapiesAsync(patientId, ["<p><strong>&nbsp;</strong><br></p>"]);
        var original = Assert.Single(Fixture.GetActiveTherapies(patientId));
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{original.Id}/edit-therapy");
        await using var scope = context;
        await page.GetByTestId("therapy-save-button").ClickAsync();
        var errors = page.Locator("#Description-errors");
        await Expect(errors).ToHaveTextAsync("La descrizione è richiesta.");
        await FillTherapyDescriptionAsync(page, "Nuova prescrizione");
        await Expect(errors).ToBeEmptyAsync();
        var leave = page.GetByTestId("patients-nav-link");
        await HandleNavigationDialogAsync(page, () => leave.ClickAsync(), discard: false);
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync("Nuova prescrizione");
        await HandleNavigationDialogAsync(page, () => leave.ClickAsync(), discard: true);
        await Expect(page.GetByTestId("patients-page")).ToBeVisibleAsync();
        Assert.Equal(original, Assert.Single(Fixture.GetActiveTherapies(patientId)));
    }

    private static async Task HandleNavigationDialogAsync(IPage page, Func<Task> navigate, bool discard,
        string type = "confirm")
    {
        var handled = new TaskCompletionSource<IDialog>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void Respond(object? sender, IDialog dialog)
        {
            try
            {
                if (discard) await dialog.AcceptAsync();
                else await dialog.DismissAsync();
                handled.TrySetResult(dialog);
            }
            catch (Exception ex)
            {
                handled.TrySetException(ex);
            }
        }

        page.Dialog += Respond;
        try
        {
            await navigate();
            var dialog = await handled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(type, dialog.Type);
            if (type == "confirm") Assert.Contains("modifiche non salvate", dialog.Message);
        }
        finally
        {
            page.Dialog -= Respond;
        }
    }

    [Fact]
    [Trait("Category", "E2ESmoke")]
    public async Task CreateTherapy_FromTemplate_ShouldShowActionsAndPrint()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var templateTitle = $"TPL-PREFILL-{seed}";
        var templateDescription = $"Template Desc {seed}";
        var patientDetails = BuildPatientDetails(seed, "Th") with { FirstName = "Nicolò", LastName = "D'Amico" };

        await Fixture.SeedTherapyTemplatesAsync([(templateTitle, templateDescription)]);
        var patientId = await SeedPatientWithDetailsAsync(patientDetails);
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;
        var writeTherapyButton = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" });
        await Expect(writeTherapyButton).ToBeVisibleAsync();
        await writeTherapyButton.ClickAsync();
        await Expect(page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();
        Assert.Contains($"/patient/{patientId}/create-therapy", page.Url, StringComparison.Ordinal);
        await AssertPatientContextCollapsedAsync(page, patientDetails);
        await Expect(page.Locator("#TemplateId option").Filter(new LocatorFilterOptions { HasText = templateTitle }))
            .ToHaveCountAsync(1);
        await page.GetByTestId("therapy-save-button").ClickAsync();
        await Expect(page.Locator("#Description-errors")).ToHaveTextAsync("La descrizione è richiesta.");
        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = templateTitle });
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(templateDescription);
        await Expect(page.Locator("#Description-errors")).ToBeEmptyAsync();
        Assert.Equal(["Annulla", "Stampa", "Salva"], await GetTherapyFormActionLabelsAsync(page));

        var pdfText = await PrintAndReadTherapyPdfAsync(page, "Nicolò_D'Amico_");
        Assert.Contains(templateDescription, pdfText);

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica terapia");
        Assert.Matches(@".*/patient/\d+/edit-therapy/(\?.*)?$", page.Url);
        await AssertPatientContextCollapsedAsync(page, patientDetails);
        await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync(
            "Terapia salvata. Se il PDF non si apre in una nuova scheda, riprova con Stampa.");
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(templateDescription);
        var saved = Assert.Single(Fixture.GetActiveTherapies(patientId));
        Assert.Contains(templateDescription, saved.Description);
        Assert.Equal($"/patient/{saved.Id}/edit-therapy/", new Uri(page.Url).AbsolutePath);
        await SubmitEditTherapyFormAsync(page);
        Assert.Equal(saved.Id, Assert.Single(Fixture.GetActiveTherapies(patientId)).Id);
    }

    [Fact]
    public async Task DuplicateTherapy_ShouldSaveAndPrintIndependentRichTextCopyForSamePatient()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var name = $"Ada{seed}";
        var patientId = await Fixture.SeedPatientAsync(name, "Verdi", $"{seed}@example.test", new DateTime(1980, 2, 1));
        await Fixture.SeedTherapiesAsync(patientId, ["<p><strong>Mattina</strong></p><ul><li>Acqua</li></ul>"],
            new DateTime(2020, 1, 1));
        var original = Assert.Single(Fixture.GetActiveTherapies(patientId));
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Mattina" })
            .GetByRole(AriaRole.Link, new() { Name = "Duplica terapia" }).ClickAsync();

        var editor = page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox);
        await Expect(editor.Locator("strong")).ToHaveTextAsync("Mattina");
        await Expect(editor.Locator("li")).ToHaveTextAsync("Acqua");
        var addition = $"Sera{seed}";
        await editor.PressAsync("Control+End");
        await page.Keyboard.InsertTextAsync($" {addition}");
        await editor.PressAsync("Tab");
        await Expect(editor).ToContainTextAsync(addition);
        await SubmitCreateTherapyFormAsync(page);

        var records = Fixture.GetActiveTherapies(patientId);
        Assert.Contains(original, records);
        var copy = Assert.Single(records, t => t.Id != original.Id);
        Assert.Contains(addition, copy.Description);
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = addition })
            .GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();
        await Expect(editor.Locator("strong")).ToHaveTextAsync("Mattina");
        await Expect(editor.Locator("li")).ToContainTextAsync("Acqua");
        await Expect(editor).ToContainTextAsync(addition);
        var text = await PrintAndReadTherapyPdfAsync(page);
        Assert.Contains($"{FormatTitleCase(name)} Verdi", text);
        Assert.Contains("Mattina", text);
        Assert.Contains("Acqua", text);
        Assert.Contains(addition, text);
        Assert.DoesNotContain("<strong>", text);
        Assert.Contains(original, Fixture.GetActiveTherapies(patientId));
    }

    [Fact]
    public async Task DuplicateTherapy_FromAnotherPatient_ShouldStartBlankAndKeepRecordsSeparate()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var ids = await Fixture.SeedPatientsAsync([
            ($"Ada{seed}", "Rossi", $"a{seed}@example.test", new DateTime(1970, 1, 1)),
            ($"Gino{seed}", "Verdi", $"b{seed}@example.test", new DateTime(1980, 1, 1))
        ]);
        var confidential = $"Privata{seed}";
        await Fixture.SeedTherapiesAsync(ids[0], [confidential]);
        var source = Assert.Single(Fixture.GetActiveTherapies(ids[0]));
        var (context, page) = await NewAuthorizedPageAsync(
            $"/patient/{ids[1]}/create-therapy?duplicateFrom={source.Id}");
        await using var scope = context;
        var editor = page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox);
        await Expect(editor).ToBeVisibleAsync();
        await Expect(editor).ToHaveTextAsync("");
        await Expect(page.Locator("main")).Not.ToContainTextAsync(confidential);
        await Expect(page.Locator("main")).Not.ToContainTextAsync(FormatTitleCase($"Ada{seed}"));

        var independent = $"Nuova{seed}";
        await FillTherapyDescriptionAsync(page, independent);
        // A rapid second click on Save must not insert a second therapy.
        await page.GetByTestId("therapy-save-button").DblClickAsync();
        await page.WaitForURLAsync($"**/patient/{ids[1]}/", new() { Timeout = 5000 });
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = independent })).ToHaveCountAsync(1);
        Assert.Equal(source, Assert.Single(Fixture.GetActiveTherapies(ids[0])));
        var saved = Assert.Single(Fixture.GetActiveTherapies(ids[1]));
        Assert.Contains(independent, saved.Description);
        Assert.DoesNotContain(confidential, saved.Description);
    }

    [Fact]
    public async Task EditTherapy_ShouldPrintLatestChangesAndSaveOnClose()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientDetails = BuildPatientDetails(seed, "EditTh");
        var patientId = await SeedPatientWithDetailsAsync(patientDetails);
        var originalDescription = $"THER-ORIG-{seed}";
        var editedDescription = $"THER-EDIT-{seed}";

        await Fixture.SeedTherapiesAsync(patientId, [originalDescription]);

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = originalDescription });
        await Expect(row).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync(originalDescription);
        await row.GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica terapia");
        await AssertPatientContextCollapsedAsync(page, patientDetails);
        Assert.Equal(["Annulla", "Stampa", "Salva"], await GetTherapyFormActionLabelsAsync(page));

        await FillTherapyDescriptionAsync(page, editedDescription);
        var pdfText = await PrintAndReadTherapyPdfAsync(page);
        Assert.Contains(editedDescription, pdfText);
        Assert.DoesNotContain(originalDescription, pdfText);
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica terapia");
        Assert.Matches(@".*/patient/\d+/edit-therapy/?$", page.Url);
        await AssertPatientContextCollapsedAsync(page, patientDetails);
        await Expect(page.GetByRole(AriaRole.Status)).ToContainTextAsync(
            "Terapia salvata. Se il PDF non si apre in una nuova scheda, riprova con Stampa.");
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(editedDescription);

        // Printing persisted the changes, so leaving without a second save must be safe.
        await page.GetByRole(AriaRole.Link, new() { Name = "Annulla" }).ClickAsync();
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = editedDescription })
            .GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(editedDescription);
        await SubmitEditTherapyFormAsync(page);
        await Expect(page.GetByText(editedDescription)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task EditAndDeleteTherapy_ShouldRemoveRow()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientId = await Fixture.SeedPatientAsync($"EditDelNome{seed}", $"EditDelCog{seed}",
            $"{seed}.eddel@example.test", new DateTime(1980, 5, 5));
        var description = $"THER-DEL-{seed}";

        // Keep one complete manual create, edit and delete journey without a template.
        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/create-therapy");
        await using var scope = context;
        await FillTherapyDescriptionAsync(page, description);
        await SubmitCreateTherapyFormAsync(page);

        var originalRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = description });
        await originalRow.GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(description);
        var editedDescription = $"THER-UPDATED-{seed}";
        await FillTherapyDescriptionAsync(page, editedDescription);
        await SubmitEditTherapyFormAsync(page);

        var editedRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = editedDescription });
        await Expect(editedRow).ToBeVisibleAsync();
        var therapy = Assert.Single(Fixture.GetActiveTherapies(patientId));
        await Expect(originalRow).ToHaveCountAsync(0);
        await editedRow.GetByRole(AriaRole.Button, new() { Name = "Elimina" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi Terapia");
        var summary = page.GetByTestId("therapy-summary-card");
        await Expect(summary).ToContainTextAsync($"Editdelnome{seed} Editdelcog{seed}");
        await Expect(summary).ToContainTextAsync(therapy.Created.ToString("dd/MM/yyyy"));
        await Expect(summary).ToContainTextAsync(editedDescription);
        await Expect(summary).Not.ToContainTextAsync(description);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync(new LocatorAssertionsToBeVisibleOptions { Timeout = 10000 });
        await Expect(editedRow).ToHaveCountAsync(0);
        await Expect(originalRow).ToHaveCountAsync(0);
        Assert.Empty(Fixture.GetActiveTherapies(patientId));
        foreach (var id in new[] { therapy.Id, int.MaxValue })
        {
            var response = await context.APIRequest.GetAsync($"/pdf/therapy/{id}");
            Assert.Equal(404, response.Status);
            Assert.False(response.Headers.ContainsKey("content-disposition"));
        }
        var csv = await context.APIRequest.GetAsync($"/patients/export-csv?search=EditDelNome{seed}");
        Assert.Equal(200, csv.Status);
        var export = await csv.TextAsync();
        Assert.Contains($"EditDelNome{seed};EditDelCog{seed};", export);
        Assert.DoesNotContain(editedDescription, export);
        Assert.DoesNotContain(description, export);
    }

    [Fact]
    public async Task CreateTherapy_ClearingTemplateSelection_ShouldClearDescriptionAndSaveClose()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var templateTitle = $"TPL-CLEAR-{seed}";
        var templateDescription = $"Template to clear {seed}";
        var manualDescription = $"Manual therapy {seed}";

        await Fixture.SeedTherapyTemplatesAsync([(templateTitle, templateDescription)]);
        var patientId = await Fixture.SeedPatientAsync($"ClrNome{seed}", $"ClrCognome{seed}", $"{seed}.clr@example.test", new DateTime(1982, 2, 2));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/create-therapy");
        await using var scope = context;
        await Expect(page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();

        await Expect(page.Locator("#TemplateId option").Filter(new LocatorFilterOptions { HasText = templateTitle }))
            .ToHaveCountAsync(1);
        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = templateTitle });
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(templateDescription);

        await page.Locator("#TemplateId").SelectOptionAsync("0");
        await Expect(page.GetByTestId("therapy-description-editor")).ToHaveTextAsync(string.Empty);

        await FillTherapyDescriptionAsync(page, manualDescription);
        await SubmitCreateTherapyFormAsync(page);
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Scrivi terapia" }))
            .ToBeVisibleAsync();
        await Expect(page.GetByText(manualDescription)).ToBeVisibleAsync();
    }

    [Fact]
    public async Task SearchTherapy_ByDate_ShouldFilterRows()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var patientId = await Fixture.SeedPatientAsync($"DateNome{seed}", $"DateCog{seed}", $"{seed}.date@example.test", new DateTime(1986, 6, 6));
        var description = $"THER-DATE-{seed}";
        var otherDescription = $"THER-OTHER-{seed}";
        await Fixture.SeedTherapiesAsync(patientId, [otherDescription], new DateTime(2001, 2, 3));
        await Fixture.SeedTherapiesAsync(patientId, [description], new DateTime(2024, 4, 15));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;

        var current = page.GetByRole(AriaRole.Row).Filter(new() { HasText = description });
        var other = page.GetByRole(AriaRole.Row).Filter(new() { HasText = otherDescription });
        await Expect(current).ToBeVisibleAsync();
        await Expect(other).ToContainTextAsync("03/02/2001");
        var count = page.Locator(".therapies-card [aria-live=polite]");
        await Expect(count).ToHaveTextAsync("2 terapie");
        const string currentDate = "15/04/2024";
        await Expect(current.GetByRole(AriaRole.Cell, new() { Name = currentDate })).ToBeVisibleAsync();
        await FillLiveFieldAsync(page.Locator("#therapySearch"), currentDate);
        await Expect(other).ToHaveCountAsync(0);
        await Expect(current).ToBeVisibleAsync();
        await Expect(count).ToHaveTextAsync("1 terapia");
        await FillLiveFieldAsync(page.Locator("#therapySearch"), "31/12/1999");
        await Expect(count).ToHaveTextAsync("0 terapie");
    }

    [Fact]
    public async Task CreateTherapy_WhenTemplateConflicts_ShouldCancelThenAppendAndPersistCombinedContent()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var firstTemplateTitle = $"TPL-BASE-{seed}";
        var secondTemplateTitle = $"TPL-APPEND-{seed}";
        var firstTemplateDescription = $"Prima parte {seed}";
        var secondTemplateDescription = $"Seconda parte {seed}";

        await Fixture.SeedTherapyTemplatesAsync([
            (firstTemplateTitle, firstTemplateDescription),
            (secondTemplateTitle, secondTemplateDescription)
        ]);

        var patientId = await Fixture.SeedPatientAsync($"ConfNome{seed}", $"ConfCognome{seed}",
            $"{seed}.conf@example.test", new DateTime(1984, 4, 4));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/create-therapy");
        await using var scope = context;
        await Expect(page.GetByTestId("therapy-description-editor").GetByRole(AriaRole.Textbox)).ToBeVisibleAsync();

        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = firstTemplateTitle });
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(firstTemplateDescription);

        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = secondTemplateTitle });
        await Expect(page.GetByRole(AriaRole.Dialog)).ToContainTextAsync(
            "Sostituire il testo esistente oppure aggiungerlo?");

        await Expect(page.GetByRole(AriaRole.Dialog).Locator("[data-cancel]")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(page.Locator("#TemplateId")).ToBeFocusedAsync();
        await Expect(page.Locator("#TemplateId option:checked")).ToHaveTextAsync(firstTemplateTitle);

        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = secondTemplateTitle });
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Annulla" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(page.Locator("#TemplateId option:checked")).ToHaveTextAsync(firstTemplateTitle);
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(firstTemplateDescription);

        await page.Locator("#TemplateId").SelectOptionAsync(new SelectOptionValue { Label = secondTemplateTitle });
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Aggiungi" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToHaveCountAsync(0);
        await Expect(page.Locator("#TemplateId option:checked")).ToHaveTextAsync(secondTemplateTitle);
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(firstTemplateDescription);
        await Expect(page.GetByTestId("therapy-description-editor")).ToContainTextAsync(secondTemplateDescription);

        await SubmitCreateTherapyFormAsync(page);

        var combinedDescriptionPreview = page.GetByRole(AriaRole.Cell).Filter(new() { HasText = firstTemplateDescription });
        await Expect(combinedDescriptionPreview).ToContainTextAsync(firstTemplateDescription);
        await Expect(combinedDescriptionPreview).ToContainTextAsync(secondTemplateDescription);
    }

    private Task<int> SeedPatientWithDetailsAsync(PatientDetails details) =>
        Fixture.SeedPatientAsync(new DottoressaIorio.Models.Patient
        {
            FirstName = details.FirstName,
            LastName = details.LastName,
            Email = details.Email,
            DateOfBirth = details.DateOfBirth,
            PlaceOfBirth = details.PlaceOfBirth,
            Gender = details.Gender,
            PhoneNumber = details.PhoneNumber,
            Notes = details.Notes
        });

    private static async Task AssertPatientContextCollapsedAsync(IPage page, PatientDetails details)
    {
        var compact = page.GetByTestId("patient-context-compact");
        var summary = page.GetByTestId("patient-context-summary");
        var toggle = page.GetByTestId("patient-context-toggle");
        var expectedDisplayName = $"{FormatTitleCase(details.FirstName)} {FormatTitleCase(details.LastName)}";

        await Expect(compact).ToBeVisibleAsync();
        await Expect(compact).ToContainTextAsync(expectedDisplayName);
        await Expect(summary).ToContainTextAsync(details.ExpectedAgeLabel);
        await Expect(summary).ToContainTextAsync(details.Gender);
        await Expect(toggle).ToHaveTextAsync("Mostra dettagli");
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(page.GetByTestId("patient-context-details")).ToHaveCountAsync(0);
        await Expect(page.GetByText("Numero di telefono")).ToHaveCountAsync(0);
        await Expect(page.GetByText(details.PhoneNumber)).ToHaveCountAsync(0);
        await Expect(page.GetByText("Note")).ToHaveCountAsync(0);
        await Expect(page.GetByText(details.Notes)).ToHaveCountAsync(0);

        await toggle.ClickAsync();
        await Expect(toggle).ToHaveTextAsync("Nascondi dettagli");
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(page.GetByTestId("patient-context-details")).ToBeVisibleAsync();
        await Expect(page.GetByText("Numero di telefono")).ToBeVisibleAsync();
        await Expect(page.GetByText(details.PhoneNumber)).ToBeVisibleAsync();
        await Expect(page.GetByText(details.Email)).ToBeVisibleAsync();
        await Expect(page.GetByText(details.Notes)).ToBeVisibleAsync();

        await toggle.ClickAsync();
        await Expect(page.GetByTestId("patient-context-details")).ToHaveCountAsync(0);
        await Expect(toggle).ToHaveTextAsync("Mostra dettagli");
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
    }

    private static PatientDetails BuildPatientDetails(string seed, string prefix)
    {
        var firstName = $"{prefix}Nome{seed}";
        var lastName = $"{prefix}Cog{seed}";
        var email = $"{seed}.{prefix.ToLowerInvariant()}@example.test";
        var phone = $"333{Random.Shared.Next(100000, 999999)}";
        var notes = $"Note terapia {seed}";
        var dateOfBirth = new DateTime(1980, 5, 5);
        var age = CalculateAge(dateOfBirth);

        return new PatientDetails(
            firstName,
            lastName,
            email,
            dateOfBirth,
            "Perugia",
            "Femmina",
            phone,
            notes,
            $"{age} anni");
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

    private sealed record PatientDetails(
        string FirstName,
        string LastName,
        string Email,
        DateTime DateOfBirth,
        string PlaceOfBirth,
        string Gender,
        string PhoneNumber,
        string Notes,
        string ExpectedAgeLabel);
}
