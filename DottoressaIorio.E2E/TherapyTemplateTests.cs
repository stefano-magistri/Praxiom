using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class TherapyTemplateTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    [Trait("Category", "E2ESmoke")]
    public async Task CrudTerapiaPrecompilata_ShouldCreateEditAndDelete()
    {
        var setup = await NewAuthorizedPageAsync("/therapy-templates");
        await using var context = setup.Context;
        var page = setup.Page;

        var seed = Guid.NewGuid().ToString("N")[..8];
        var addedTitle = $"AAA ADD TEST {seed}";
        var editedTitle = $"AAA MODIFICA TEST {seed}";
        var addedTitleDisplayed = FormatTitleCase(addedTitle);
        var editedTitleDisplayed = FormatTitleCase(editedTitle);
        var addedDescription = $"AGGIUNGI TEST Descrizione: {seed}";
        var editedDescription = $"MODIFICA TEST Descrizione: {seed}";

        await page.GetByTestId("create-therapy-template-page-link").ClickAsync();
        await FillBoundFieldAsync(page.Locator("#Title"), addedTitle);
        await page.GetByRole(AriaRole.Button, new() { Name = "Salva" }).ClickAsync();
        var errors = page.Locator("#TemplateDescription-errors");
        await Expect(errors).ToHaveTextAsync("La descrizione è richiesta.");
        await FillTemplateDescriptionAsync(page, addedDescription);
        await Expect(errors).ToBeEmptyAsync();
        await SubmitTemplateFormAsync(page);

        await FilterTemplatesAsync(page, addedTitle);
        var addedRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = addedTitleDisplayed });
        await Expect(addedRow).ToBeVisibleAsync();
        await Expect(addedRow).ToContainTextAsync(addedTitleDisplayed);

        await addedRow.GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica terapia precompilata");
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Annulla" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Rimuovi" })).ToHaveCountAsync(0);

        await FillBoundFieldAsync(page.Locator("#Title"), editedTitle);
        await FillTemplateDescriptionAsync(page, editedDescription);
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Terapie precompilate");

        await FilterTemplatesAsync(page, editedTitle);
        var editedRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = editedTitleDisplayed });
        await Expect(editedRow).ToBeVisibleAsync();
        await Expect(editedRow).ToContainTextAsync(editedTitleDisplayed);

        await editedRow.GetByRole(AriaRole.Button, new() { Name = "Elimina" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Rimuovi terapia precompilata");
        await Expect(page.GetByTestId("therapy-template-summary-card")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("therapy-template-summary-title")).ToHaveTextAsync(editedTitle);
        await Expect(page.GetByTestId("therapy-template-summary-description")).ToContainTextAsync(editedDescription);

        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Rimuovi" }).ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Terapie precompilate");

        await FilterTemplatesAsync(page, editedTitle);
        await Expect(page.GetByText("Nessuna terapia precompilata trovata.")).ToBeVisibleAsync();
        await Expect(editedRow).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task AggiungiTerapiaPrecompilata_ShouldCreateTemplate()
    {
        var setup = await NewAuthorizedPageAsync("/therapy-templates");
        await using var context = setup.Context;
        var page = setup.Page;

        var seed = Guid.NewGuid().ToString("N")[..8];
        var title = $"ADD TEMPLATE {seed}";
        var titleDisplayed = FormatTitleCase(title);
        var description = $"Template description {seed}";

        await page.GetByTestId("create-therapy-template-page-link").ClickAsync();
        await FillBoundFieldAsync(page.Locator("#Title"), title);
        await FillTemplateDescriptionAsync(page, description);
        await SubmitTemplateFormAsync(page);

        await FilterTemplatesAsync(page, title);
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = titleDisplayed });
        await Expect(row).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync(titleDisplayed);
    }

    [Fact]
    public async Task AggiungiTerapiaPrecompilata_DuplicateTitle_ShouldStayOnCreateAndShowWarning()
    {
        var setup = await NewAuthorizedPageAsync("/create-therapy-template");
        await using var context = setup.Context;
        var page = setup.Page;

        var seed = Guid.NewGuid().ToString("N")[..8];
        var title = $"DUP TEMPLATE {seed}";
        var description = $"Template description {seed}";

        await FillBoundFieldAsync(page.Locator("#Title"), title);
        await FillTemplateDescriptionAsync(page, description);
        await SubmitTemplateFormAsync(page);

        await page.GetByTestId("create-therapy-template-page-link").ClickAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Nuova terapia precompilata");
        await FillBoundFieldAsync(page.Locator("#Title"), title);
        await FillTemplateDescriptionAsync(page, $"Another description {seed}");
        await SubmitTemplateFormExpectDuplicateAsync(page);

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Nuova terapia precompilata");
    }

    [Fact]
    public async Task EditTemplate_WithFormattedDescription_ShouldKeepFormattingAfterSaveAndReopen()
    {
        var seed = Guid.NewGuid().ToString("N")[..8];
        var title = $"Rich Template {seed}";

        await Fixture.SeedTherapyTemplatesAsync([
            (title, "<p><strong>Mattina</strong></p><ul><li>Acqua</li></ul>")
        ]);

        var (context, page) = await NewAuthorizedPageAsync("/therapy-templates");
        await using var scope = context;
        await FilterTemplatesAsync(page, title);

        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = title });
        await Expect(row).ToBeVisibleAsync();
        await Expect(row).ToContainTextAsync("Rich Template");
        await row.GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Modifica terapia precompilata");
        await Expect(page.GetByTestId("template-description-editor").Locator(".ql-editor strong"))
            .ToContainTextAsync("Mattina");
        await Expect(page.GetByTestId("template-description-editor").Locator(".ql-editor li"))
            .ToContainTextAsync("Acqua");

        await SubmitTemplateFormAsync(page);

        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Terapie precompilate");
        await FilterTemplatesAsync(page, title);
        await Expect(row).ToContainTextAsync("Rich Template");
        await row.GetByRole(AriaRole.Button, new() { Name = "Modifica" }).ClickAsync();

        await Expect(page.GetByTestId("template-description-editor").Locator(".ql-editor strong"))
            .ToContainTextAsync("Mattina");
        await Expect(page.GetByTestId("template-description-editor").Locator(".ql-editor li"))
            .ToContainTextAsync("Acqua");
    }
}
