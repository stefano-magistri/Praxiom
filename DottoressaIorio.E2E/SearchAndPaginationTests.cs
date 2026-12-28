using System.Text;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
public sealed class SearchAndPaginationTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    public async Task Patients_SearchAndPagination_ShouldWork()
    {
        var seed = Guid.NewGuid().ToString("N")[..6];
        var prefix = $"PAGPAZ{seed}";

        await Fixture.SeedPatientsAsync(
            Enumerable.Range(0, 10).Append(11).Select(i => (
                FirstName: $"{prefix}{i:D2}",
                LastName: "LN",
                Email: $"{prefix.ToLowerInvariant()}{i:D2}@example.test",
                DateOfBirth: new DateTime(1980, 1, 1))));

        var (context, page) = await NewAuthorizedPageAsync("/");
        await using var scope = context;
        var rows = page.GetByTestId("patients-page").Locator("tbody tr");
        await FillLiveFieldAsync(page.Locator("#search"), $"{prefix}0");
        await Expect(rows).ToHaveCountAsync(10);
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("10 pazienti");
        await Expect(PageControls(page)).ToHaveCountAsync(0);
        await FillLiveFieldAsync(page.Locator("#search"), prefix);
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("11 pazienti");
        await Expect(rows).ToHaveCountAsync(10);
        await Expect(page.GetByText($"{prefix}11")).ToHaveCountAsync(0);

        var pageTwoButton = PageControls(page).GetByRole(AriaRole.Button, new() { Name = "Pagina 2", Exact = true });
        await Expect(pageTwoButton).ToBeVisibleAsync();
        await pageTwoButton.ClickAsync();

        await Expect(page.GetByText($"{prefix}11")).ToBeVisibleAsync();
        await Expect(rows).ToHaveCountAsync(1);

        await FillLiveFieldAsync(page.Locator("#search"), $"{prefix}03");
        await Expect(page.GetByText($"{prefix}03")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("1 paziente");
        await Expect(PageControls(page)).ToHaveCountAsync(0);
        await FillLiveFieldAsync(page.Locator("#search"), $"{prefix}missing");
        await Expect(page.GetByText("Nessun paziente trovato.")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("0 pazienti");
        await Expect(page.GetByTestId("export-csv-link")).ToHaveCountAsync(0);
        await FillLiveFieldAsync(page.Locator("#search"), "");
        await Expect(rows).ToHaveCountAsync(10);
        await Expect(PageControls(page).GetByTestId("pagination-prev")).ToBeDisabledAsync();
        await Expect(page.GetByTestId("export-csv-link")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Patients_PaginationPrevNext_ShouldMoveActivePage()
    {
        var seed = Guid.NewGuid().ToString("N")[..6];
        var prefix = $"PAGNAV{seed}";

        await Fixture.SeedPatientsAsync(
            Enumerable.Range(1, 11).Select(i => (
                FirstName: $"{prefix}{i:D2}",
                LastName: "LN",
                Email: $"{prefix.ToLowerInvariant()}{i:D2}@example.test",
                DateOfBirth: new DateTime(1980, 1, 1))));

        var (context, page) = await NewAuthorizedPageAsync("/");
        await using var scope = context;
        await FillLiveFieldAsync(page.Locator("#search"), prefix);
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("11 pazienti");

        var pagination = PageControls(page);
        var prevButton = pagination.GetByTestId("pagination-prev");
        var nextButton = pagination.GetByTestId("pagination-next");

        await Expect(prevButton).ToBeDisabledAsync();
        await Expect(pagination.Locator("li.page-item.active[aria-current=page] .page-link")).ToHaveTextAsync("1");

        await nextButton.ClickAsync();
        await Expect(pagination.Locator("li.page-item.active[aria-current=page] .page-link")).ToHaveTextAsync("2");
        await Expect(page.GetByText($"{prefix}11")).ToBeVisibleAsync();

        await prevButton.ClickAsync();
        await Expect(pagination.Locator("li.page-item.active[aria-current=page] .page-link")).ToHaveTextAsync("1");
        await Expect(prevButton).ToBeDisabledAsync();
    }

    [Fact]
    public async Task TherapyTemplates_SearchAndPagination_ShouldWork()
    {
        var seed = Guid.NewGuid().ToString("N")[..6];
        var prefix = $"PAGTPL-{seed}";
        var finalDescription = $"Descrizione {prefix}-11";
        var filteredDescription = $"Descrizione {prefix}-04";

        await Fixture.SeedTherapyTemplatesAsync(
            Enumerable.Range(1, 11)
                .Select(i => ($"{prefix}-{i:D2}", $"Descrizione {prefix}-{i:D2}")));

        var (context, page) = await NewAuthorizedPageAsync("/therapy-templates");
        await using var scope = context;
        await Expect(page.Locator("#templateSearch")).ToBeVisibleAsync();
        await Expect(page.GetByTestId("create-therapy-template-page-link")).ToBeVisibleAsync();
        await FillLiveFieldAsync(page.Locator("#templateSearch"), prefix);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = $"{prefix}-01" })).ToBeVisibleAsync();

        var pagination = PageControls(page);
        var pageTwoButton = pagination.GetByRole(AriaRole.Button, new() { Name = "Pagina 2", Exact = true });
        await Expect(pageTwoButton).ToBeVisibleAsync();
        await pageTwoButton.ClickAsync();
        await Expect(pagination.Locator("li.page-item.active[aria-current=page] .page-link")).ToHaveTextAsync("2");

        var finalRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = finalDescription });
        await Expect(finalRow).ToBeVisibleAsync();
        await Expect(finalRow).ToContainTextAsync(finalDescription);

        await FillLiveFieldAsync(page.Locator("#templateSearch"), $"{prefix}-04");
        var filteredRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = filteredDescription });
        await Expect(filteredRow).ToBeVisibleAsync();
        await Expect(filteredRow).ToContainTextAsync(filteredDescription);
    }

    [Fact]
    public async Task PatientTherapies_SearchAndPagination_ShouldWork()
    {
        var seed = Guid.NewGuid().ToString("N")[..6];
        var patientId = (await Fixture.SeedPatientsAsync([
            ($"THP{seed}", "LN", $"thp{seed}@example.test", new DateTime(1984, 4, 4))
        ])).Single();

        var prefix = $"PAGTH-{seed}";
        await Fixture.SeedTherapiesAsync(patientId, Enumerable.Range(1, 9).Select(i => $"{prefix}-{i:D2}"));

        var (context, page) = await NewAuthorizedPageAsync($"/patient/{patientId}/");
        await using var scope = context;
        await FillLiveFieldAsync(page.Locator("#therapySearch"), prefix);

        var pageTwoButton = PageControls(page).GetByRole(AriaRole.Button, new() { Name = "Pagina 2", Exact = true });
        await Expect(pageTwoButton).ToBeVisibleAsync();
        await pageTwoButton.ClickAsync();

        await Expect(page.GetByText($"{prefix}-01")).ToBeVisibleAsync();

        await FillLiveFieldAsync(page.Locator("#therapySearch"), $"{prefix}-09");
        await Expect(page.GetByText($"{prefix}-09")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Patients_ExportCsv_ShouldRespectActiveFilters()
    {
        var seed = Guid.NewGuid().ToString("N")[..6];
        var filterToken = $"CSVMATCH{seed}";
        var matchingPrefix = $"{filterToken}A";
        var matchingNoTherapyPrefix = $"{filterToken}B";
        var otherPrefix = $"CSVNO{seed}";

        var patientIds = await Fixture.SeedPatientsAsync([
            ($"{matchingPrefix}", "Rossi", $"{matchingPrefix.ToLowerInvariant()}@example.test", new DateTime(1980, 1, 1)),
            ($"{matchingNoTherapyPrefix}", "Verdi", $"{matchingNoTherapyPrefix.ToLowerInvariant()}@example.test", new DateTime(1982, 2, 2)),
            ($"{otherPrefix}", "Bianchi", $"{otherPrefix.ToLowerInvariant()}@example.test", new DateTime(1981, 1, 1))
        ]);

        await Fixture.SeedTherapiesAsync(patientIds[0], ["Terapia filtro, \"confermata\""]);
        await Fixture.SeedTherapiesAsync(patientIds[2], ["Terapia esclusa"]);
        var extraNames = Enumerable.Range(1, 9).Select(i => $"{filterToken}C{i}").ToArray();
        await Fixture.SeedPatientsAsync(extraNames.Select(name =>
            (name, "Zeta", $"{name}@example.test", new DateTime(1990, 1, 1))));

        var (context, page) = await NewAuthorizedPageAsync("/");
        await using var scope = context;
        await FillLiveFieldAsync(page.Locator("#search"), filterToken);
        await Expect(page.GetByText(matchingPrefix)).ToBeVisibleAsync();
        await Expect(page.GetByText(matchingNoTherapyPrefix)).ToBeVisibleAsync();
        await Expect(page.GetByTestId("patients-page").Locator("[aria-live=polite]")).ToHaveTextAsync("11 pazienti");
        await PageControls(page).GetByTestId("pagination-next").ClickAsync();
        await Expect(page.GetByText(extraNames[^1])).ToBeVisibleAsync();
        await Expect(page.GetByText(matchingPrefix)).ToHaveCountAsync(0);

        var download = await page.RunAndWaitForDownloadAsync(async () =>
            await page.GetByTestId("export-csv-link").ClickAsync());

        Assert.Equal($"pazienti-filtrati-{DateTime.Today:yyyy-MM-dd}.csv", download.SuggestedFilename);

        var downloadPath = await download.PathAsync();
        Assert.NotNull(downloadPath);

        var content = await File.ReadAllTextAsync(downloadPath!, Encoding.UTF8);

        Assert.Contains($"Export pazienti e terapie - {DateTime.Today:dd/MM/yyyy}", content);
        Assert.Contains(matchingPrefix, content);
        Assert.Contains(matchingNoTherapyPrefix, content);
        Assert.DoesNotContain(otherPrefix, content);
        Assert.Contains("\"Terapia filtro, \"\"confermata\"\"\"", content);
        Assert.DoesNotContain("Terapia esclusa", content);
        var rows = content.ReplaceLineEndings("\n").Split('\n').Skip(3).Where(line => line.Length > 0).ToArray();
        Assert.Equal([matchingPrefix, matchingNoTherapyPrefix, .. extraNames], rows.Select(row => row.Split(';')[0]));
        Assert.Contains("\"Terapia filtro, \"\"confermata\"\"\"", rows[0]);
        Assert.All(rows.Skip(1), row => Assert.Empty(row.Split(';')[5]));
    }

    // The pagers above and below the results have identical accessible names.
    private static ILocator PageControls(IPage page) =>
        page.GetByRole(AriaRole.Navigation, new() { Name = "Paginazione" }).First;
}
