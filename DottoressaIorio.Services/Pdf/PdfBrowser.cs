using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

namespace DottoressaIorio.Services.Pdf;

/// <summary>Shares only the rendering process. Each print owns its own context.</summary>
public sealed class PdfBrowser : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private IPlaywright? driver;
    private IBrowser? browser;
    private bool disposed;

    internal async Task<IBrowser> GetAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (browser is { IsConnected: true })
                return browser;

            // A disconnected browser may also mean its Playwright driver exited.
            driver?.Dispose();
            driver = null;
            PlaywrightLauncher.ConfigurePlaywrightEnvironment();
            var playwright = await Playwright.CreateAsync();
            try
            {
                browser = await PlaywrightLauncher.LaunchBrowserAsync(playwright);
                driver = playwright;
                return browser;
            }
            catch
            {
                playwright.Dispose();
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (disposed)
                return;

            disposed = true;
            if (browser is { IsConnected: true })
                await browser.CloseAsync();
        }
        finally
        {
            driver?.Dispose();
            driver = null;
            gate.Release();
        }
    }
}

internal sealed class PdfBrowserWarmup(PdfBrowser browser, ILogger<PdfBrowserWarmup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await browser.GetAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Chromium warmup failed. Printing will retry on demand.");
        }
    }
}
