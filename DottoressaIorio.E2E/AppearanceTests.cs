using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace DottoressaIorio.E2E;

[Collection(PlaywrightCollection.Name)]
[Trait("Category", "E2E")]
public sealed class AppearanceTests(PlaywrightFixture fixture) : E2eTestBase(fixture)
{
    [Fact]
    public async Task Theme_FollowsSystemUntilOverridden_AndPersistsAcrossReload()
    {
        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;
        var html = page.Locator("html");
        var theme = page.Locator("#theme-select");
        await Expect(theme).ToHaveValueAsync("system");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await theme.SelectOptionAsync("light");
        await page.ReloadAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "light");
        await Expect(theme).ToHaveValueAsync("light");
        await page.GetByTestId("settings-nav-link").ClickAsync();
        await Expect(page.Locator("[name=appearance][value=light]")).ToBeCheckedAsync();
        await page.Locator("[name=appearance][value=system]").CheckAsync();
        await Expect(theme).ToHaveValueAsync("system");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await Expect(html).ToHaveAttributeAsync("data-theme", "light");
    }

    [Fact]
    public async Task Menu_RetainsDesktopChoiceAndContainsMobileKeyboardFocus()
    {
        var (context, page) = await NewAuthorizedPageAsync();
        await using var scope = context;
        var toggle = page.Locator("#collapse");
        var menu = page.Locator("#menu");
        var sidebar = page.Locator("#sidebarMenu");
        async Task CheckEdgeAsync()
        {
            var button = await toggle.BoundingBoxAsync();
            var bar = await sidebar.BoundingBoxAsync();
            Assert.NotNull(button);
            Assert.NotNull(bar);
            Assert.Equal(bar.X + bar.Width, button.X + button.Width / 2, 1);
            Assert.True(await sidebar.EvaluateAsync<bool>("el => el.scrollWidth === el.clientWidth"));
        }

        await CheckEdgeAsync();
        await toggle.PressAsync("Enter");
        await page.ReloadAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(sidebar).ToHaveCSSAsync("width", "76px");
        await CheckEdgeAsync();
        await Expect(sidebar.Locator(".mark")).ToBeVisibleAsync();
        await Expect(menu).ToBeHiddenAsync();
        await Expect(sidebar.Locator("#theme-select")).ToBeVisibleAsync();
        await page.SetViewportSizeAsync(1024, 350);
        Assert.True(await sidebar.EvaluateAsync<bool>("el => el.scrollWidth === el.clientWidth && el.scrollHeight > el.clientHeight"));
        Assert.True(await sidebar.Locator("#theme-select").EvaluateAsync<bool>("el => el.clientHeight >= 40"));
        await toggle.ClickAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await CheckEdgeAsync();
        await toggle.ClickAsync();
        await page.SetViewportSizeAsync(360, 740);
        await Expect(toggle).ToBeHiddenAsync();
        await Expect(sidebar).ToBeHiddenAsync();
        await menu.PressAsync("Space");
        await Expect(page.GetByTestId("patients-nav-link")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(page.Locator("#drawer-close")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(page.Locator("#theme-select")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeFocusedAsync();
        await menu.ClickAsync();
        await page.GetByTestId("guide-nav-link").ClickAsync();
        await Expect(sidebar).ToBeHiddenAsync();
        await Expect(page.GetByTestId("page-heading")).ToHaveTextAsync("Guida");
        await page.SetViewportSizeAsync(1280, 800);
        await Expect(sidebar).ToHaveCSSAsync("width", "76px");
    }

    [Fact]
    public async Task Editor_AllowsKeyboardExitWithSystemAccessibilityPreferences()
    {
        var (context, page) = await NewAuthorizedPageAsync("/create-therapy-template");
        await using var scope = context;
        await page.SetViewportSizeAsync(320, 760);
        await page.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active, ReducedMotion = ReducedMotion.Reduce });
        var editor = page.Locator(".ql-editor");
        await editor.FocusAsync();
        await Expect(editor).ToHaveAttributeAsync("aria-label", "Descrizione terapia precompilata");
        await page.Keyboard.PressAsync("Tab");
        var cancel = page.GetByRole(AriaRole.Link, new() { Name = "Annulla" });
        await Expect(cancel).ToBeFocusedAsync();
        await Expect(cancel).ToHaveCSSAsync("outline-style", "solid");
        await page.Keyboard.PressAsync("Shift+Tab");
        await Expect(editor).ToBeFocusedAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Fact]
    public async Task GuideAndStandaloneError_UseSharedThemeWithoutHorizontalOverflow()
    {
        var (context, page) = await NewAuthorizedPageAsync("/guide");
        await using var scope = context;
        await Expect(page.Locator(".guide-card img")).ToHaveCountAsync(9);
        Assert.True(await page.Locator(".guide-card img").EvaluateAllAsync<bool>(
            "images => images.every(image => image.complete && image.naturalWidth > 0 && image.alt)"));

        foreach (var width in new[] { 1366, 320 })
        {
            await page.SetViewportSizeAsync(width, 900);
            foreach (var theme in new[] { "dark", "light" })
            {
                await page.GotoAsync("/guide");
                if (width <= 750) await page.Locator("#menu").ClickAsync();
                await page.Locator("#theme-select").SelectOptionAsync(theme);
                if (width <= 750) await page.Keyboard.PressAsync("Escape");
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
                await page.GotoAsync("/Error");
                await Expect(page.Locator("main h1")).ToHaveTextAsync("Errore.");
                await Expect(page.Locator("html")).ToHaveCSSAsync("color-scheme", theme);
                Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            }
        }
    }
}
