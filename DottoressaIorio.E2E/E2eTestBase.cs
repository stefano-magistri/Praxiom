using System.Text.RegularExpressions;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using UglyToad.PdfPig;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

/// <summary>
/// Provides common Playwright helpers for authenticated end-to-end scenarios.
/// </summary>
[Trait("Category", "E2E")]
[Trait("OS", "Windows")]
public abstract class E2eTestBase(PlaywrightFixture fixture)
{
    protected PlaywrightFixture Fixture { get; } = fixture;

    /// <summary>
    /// Creates a browser page and waits for the authenticated shell to become interactive.
    /// </summary>
    protected async Task<(PageSession Context, IPage Page)> NewAuthorizedPageAsync(
        string path = "/", PlaywrightFixture? host = null, [CallerMemberName] string test = "")
    {
        var fixtureHost = host ?? Fixture;
        var context = await fixtureHost.NewContextAsync();
        var session = new PageSession(context, fixtureHost.Settings.BaseUrl, test);
        try
        {
            var page = await context.NewPageAsync();
            session.Observe(page);
            await InitializePageAsync(page, path);
            return (session, page);
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    private static async Task InitializePageAsync(IPage page, string path)
    {
        // InteractiveServer replaces the prerendered main element. Capture it before
        // navigation so even a fast circuit connection cannot race the readiness check.
        await page.AddInitScriptAsync("""
            const observer = new MutationObserver(() => {
                const main = document.getElementById('main');
                if (!main) return;
                window.prerenderedMain = main;
                observer.disconnect();
            });
            observer.observe(document, { childList: true, subtree: true });
            """);
        await NavigateToInteractivePageAsync(page, path);
    }

    // xUnit reports the outcome after teardown. CI collects only files for failed
    // methods from the staging directory. Keep network bodies and headers out of it.
    protected sealed class PageSession(IBrowserContext context, string baseUrl, string test) : IAsyncDisposable
    {
        public IAPIRequestContext APIRequest => context.APIRequest;
        private readonly string? directory = Environment.GetEnvironmentVariable("E2E_DIAGNOSTICS");
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> events = new();
        private IPage? page;

        internal void Observe(IPage current)
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            page = current;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            void Record(string message) => events.Enqueue($"{watch.ElapsedMilliseconds}ms {message}");
            page.FrameNavigated += (_, _) => Record("navigation");
            page.Load += (_, _) => Record("loaded");
            page.PageError += (_, _) => Record("page error");
            page.RequestFailed += (_, _) => Record("request failed");
            page.Response += (_, response) =>
            {
                if (response.Status >= 400 || response.Request.IsNavigationRequest)
                    Record($"HTTP {response.Status} {response.Request.ResourceType}");
            };
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (page is null || string.IsNullOrWhiteSpace(directory)) return;
                Directory.CreateDirectory(directory);
                var prefix = Path.Combine(directory, $"{test}-{Guid.NewGuid():N}");
                await File.WriteAllLinesAsync(prefix + ".trace.txt", events);
                var origin = new Uri(baseUrl);
                if (!page.IsClosed && origin.IsLoopback && Uri.TryCreate(page.Url, UriKind.Absolute, out var url)
                    && url.GetLeftPart(UriPartial.Authority) == origin.GetLeftPart(UriPartial.Authority)
                    && await page.Locator("#main").IsVisibleAsync())
                {
                    await page.ScreenshotAsync(new()
                    {
                        Path = prefix + ".png", Timeout = 3000,
                        Mask = [page.Locator("input, textarea, [contenteditable], tbody, .patient-context-card, pre, iframe")]
                    });
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"E2E diagnostics unavailable ({ex.GetType().Name}).");
            }
            finally
            {
                await context.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// Verifies that the current page is not showing the authorization failure shell.
    /// </summary>
    protected static async Task EnsureAuthorizedShellAsync(IPage page)
    {
        var notAuthorized = page.GetByText("Non sei autorizzato a visualizzare questo contenuto.");
        if (await notAuthorized.IsVisibleAsync())
            throw new InvalidOperationException(
                "App returned 'Not authorized'. For automated E2E, run the app with Authentication__UseNegotiate=false or configure CI authentication.");

        await Expect(page.GetByTestId("patients-nav-link")).ToBeVisibleAsync();
    }

    protected static async Task NavigateToInteractivePageAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await EnsureAuthorizedShellAsync(page);
        await page.WaitForFunctionAsync("""
            () => window.prerenderedMain && !window.prerenderedMain.isConnected &&
                document.getElementById('main') !== null
            """, null, new() { Timeout = 5000 });
        await page.EvaluateAsync("delete window.prerenderedMain");
        await Expect(page.GetByTestId("patients-nav-link")).ToBeVisibleAsync();
    }

    protected static Task FillTherapyDescriptionAsync(IPage page, string value) =>
        FillRichTextEditorAsync(page.GetByTestId("therapy-description-editor"), value);

    protected static Task FillTemplateDescriptionAsync(IPage page, string value) =>
        FillRichTextEditorAsync(page.GetByTestId("template-description-editor"), value);

    private static async Task FillRichTextEditorAsync(ILocator editor, string value)
    {
        // Quill creates the editable textbox in OnAfterRenderAsync.
        var input = editor.GetByRole(AriaRole.Textbox);
        await input.ClickAsync();
        await input.PressAsync("Control+A");
        await input.PressAsync("Backspace");
        if (!string.IsNullOrEmpty(value))
            await input.Page.Keyboard.InsertTextAsync(value);

        await input.PressAsync("Tab");
        await Expect(input).Not.ToBeFocusedAsync();
        await Expect(input).ToHaveTextAsync(value);
    }

    protected static async Task FillBoundFieldAsync(ILocator locator, string value)
    {
        await Expect(locator).ToBeVisibleAsync();
        await locator.FocusAsync();
        await locator.FillAsync(value);
        // Blazor's default binding commits on change when the control loses focus.
        await locator.BlurAsync();
        await Expect(locator).Not.ToBeFocusedAsync();
        await Expect(locator).ToHaveValueAsync(value);
    }

    protected static async Task SubmitTemplateFormAsync(IPage page)
    {
        try
        {
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
            await page.WaitForURLAsync("**/therapy-templates", new PageWaitForURLOptions { Timeout = 5000 });
            await Expect(page.Locator("#templateSearch")).ToBeVisibleAsync();
        }
        catch (TimeoutException)
        {
            var warnings = await page.Locator(".alert").AllInnerTextsAsync();
            var validation = await page.Locator(".validation-message").AllInnerTextsAsync();
            var details = string.Join(" | ", warnings.Concat(validation).Where(x => !string.IsNullOrWhiteSpace(x)));

            throw new TimeoutException(
                $"Template form did not navigate to /therapy-templates. Current URL: {page.Url}. Messages: {details}");
        }
    }

    protected static async Task SubmitTemplateFormExpectDuplicateAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();

        var duplicateTitleWarning = page.GetByRole(AriaRole.Alert).Filter(new LocatorFilterOptions
        {
            HasText = "Il titolo"
        });

        await Expect(duplicateTitleWarning).ToBeVisibleAsync();
        await Expect(duplicateTitleWarning).ToContainTextAsync("esiste");

        if (page.Url.Contains("/therapy-templates", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Duplicate template should not navigate to /therapy-templates.");
    }

    protected static async Task SubmitCreatePatientFormAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();

        var duplicatePatientWarning = page.GetByRole(AriaRole.Alert).Filter(new LocatorFilterOptions
        {
            HasText = "Il paziente giá esiste"
        });

        try
        {
            await page.WaitForURLAsync(new Regex(@".*/patient/\d+/?$"), new PageWaitForURLOptions { Timeout = 5000 });
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Scrivi terapia" })).ToBeVisibleAsync();
            return;
        }
        catch (TimeoutException ex)
        {
            if (await duplicatePatientWarning.IsVisibleAsync())
                throw new InvalidOperationException("Unexpected duplicate patient warning. Creation was not confirmed.", ex);
        }

        var warnings = await page.Locator(".alert").AllInnerTextsAsync();
        var validation = await page.Locator(".validation-message").AllInnerTextsAsync();
        var details = string.Join(" | ", warnings.Concat(validation).Where(x => !string.IsNullOrWhiteSpace(x)));

        throw new TimeoutException(
            $"Patient form did not navigate to /patient/{{id}}/. Current URL: {page.Url}. Messages: {details}");
    }

    protected static async Task SubmitCreateTherapyFormAsync(IPage page)
    {
        try
        {
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
            await page.WaitForURLAsync(new Regex(@".*/patient/\d+/?$"), new PageWaitForURLOptions { Timeout = 5000 });
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Scrivi terapia" })).ToBeVisibleAsync();
        }
        catch (TimeoutException)
        {
            var validation = await page.Locator(".validation-message").AllInnerTextsAsync();
            var details = string.Join(" | ", validation.Where(x => !string.IsNullOrWhiteSpace(x)));

            throw new TimeoutException(
                $"Therapy form did not navigate to /patient/{{id}}/. Current URL: {page.Url}. Messages: {details}");
        }
    }

    protected static async Task SubmitEditTherapyFormAsync(IPage page)
    {
        try
        {
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
            await page.WaitForURLAsync(new Regex(@".*/patient/\d+/?$"), new PageWaitForURLOptions { Timeout = 5000 });
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Scrivi terapia" })).ToBeVisibleAsync();
        }
        catch (TimeoutException)
        {
            var validation = await page.Locator(".validation-message").AllInnerTextsAsync();
            var details = string.Join(" | ", validation.Where(x => !string.IsNullOrWhiteSpace(x)));

            throw new TimeoutException(
                $"Edit therapy form did not navigate to /patient/{{id}}/. Current URL: {page.Url}. Messages: {details}");
        }
    }

    protected static Task<string[]> GetTherapyFormActionLabelsAsync(IPage page)
    {
        return page.GetByTestId("therapy-form-actions").Locator("a.btn, button.btn").EvaluateAllAsync<string[]>(
            "nodes => nodes.map(node => (node.textContent || '').trim()).filter(Boolean)");
    }

    protected static async Task<IPage> ClickPrintExpectPopupAsync(IPage page)
    {
        var popupTask = page.WaitForPopupAsync();
        await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Stampa" }).ClickAsync();
        return await popupTask;
    }

    protected static async Task<string> PrintAndReadTherapyPdfAsync(
        IPage page, string? filenamePrefix = null, int minimumPages = 1)
    {
        // Chromium's PDF viewer can discard the navigation body before BodyAsync runs.
        // Capture the real server response and forward that same response to the popup.
        const string pattern = "**/pdf/therapy/**";
        var pdf = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task CapturePdfAsync(IRoute route)
        {
            try
            {
                var response = await route.FetchAsync(new() { MaxRedirects = 0 });
                await route.FulfillAsync(new() { Response = response });
                Assert.Equal(200, response.Status);
                Assert.Equal("application/pdf", response.Headers["content-type"].Split(';')[0].Trim(), ignoreCase: true);
                var header = response.Headers["content-disposition"];
                Assert.All(header, c => Assert.InRange(c, ' ', '~'));
                var disposition = System.Net.Http.Headers.ContentDispositionHeaderValue.Parse(header);
                Assert.Equal("inline", disposition.DispositionType);
                Assert.EndsWith(".pdf", disposition.FileName?.Trim('"'));
                Assert.EndsWith(".pdf", disposition.FileNameStar);
                if (filenamePrefix != null) Assert.StartsWith(filenamePrefix, disposition.FileNameStar);
                pdf.TrySetResult(await response.BodyAsync());
            }
            catch (Exception ex)
            {
                pdf.TrySetException(ex);
            }
        }

        await page.Context.RouteAsync(pattern, CapturePdfAsync);
        IPage? popup = null;
        try
        {
            popup = await ClickPrintExpectPopupAsync(page);
            using var document = PdfDocument.Open(await pdf.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.True(document.NumberOfPages >= minimumPages);
            return string.Join("\n", document.GetPages().Select(p => p.Text))
                .Normalize(System.Text.NormalizationForm.FormKC);
        }
        finally
        {
            await page.Context.UnrouteAsync(pattern, (Func<IRoute, Task>)CapturePdfAsync);
            if (popup is not null) await popup.CloseAsync();
        }
    }

    protected static async Task ClickPrintExpectNoPopupAsync(IPage page)
    {
        var opened = new TaskCompletionSource<IPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnPopup(object? sender, IPage popup) => opened.TrySetResult(popup);

        page.Popup += OnPopup;
        try
        {
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Stampa" }).ClickAsync();
            IPage popup;
            try
            {
                popup = await opened.Task.WaitAsync(TimeSpan.FromMilliseconds(1500));
            }
            catch (TimeoutException)
            {
                return;
            }
            await popup.CloseAsync();
            throw new InvalidOperationException("Unexpected print popup opened.");
        }
        finally
        {
            page.Popup -= OnPopup;
        }
    }

    protected static async Task SubmitEditPatientFormAsync(IPage page)
    {
        try
        {
            await page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Salva" }).ClickAsync();
            await page.WaitForURLAsync(new Regex(@".*/patient/\d+/?$"), new PageWaitForURLOptions { Timeout = 5000 });
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Scrivi terapia" })).ToBeVisibleAsync();
        }
        catch (TimeoutException)
        {
            var warnings = await page.Locator(".alert").AllInnerTextsAsync();
            var validation = await page.Locator(".validation-message").AllInnerTextsAsync();
            var details = string.Join(" | ", warnings.Concat(validation).Where(x => !string.IsNullOrWhiteSpace(x)));

            throw new TimeoutException(
                $"Edit patient form did not navigate to /patient/{{id}}/. Current URL: {page.Url}. Messages: {details}");
        }
    }

    protected static async Task FilterTemplatesAsync(IPage page, string term)
    {
        await FillLiveFieldAsync(page.Locator("#templateSearch"), term);
    }

    protected static async Task FillLiveFieldAsync(ILocator locator, string value)
    {
        await locator.FocusAsync();
        await locator.FillAsync(value);
    }

    protected static string FormatTitleCase(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(value.ToLower(CultureInfo.CurrentCulture));
    }
}
