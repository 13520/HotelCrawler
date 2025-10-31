using HotelCrawler.Models;
using HotelCrawler.Utils;
using Microsoft.Playwright;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HotelCrawler
{
    public class Crawler
    {
        private readonly HotelExtractor _extractor = new();
        private readonly PagePreparer _preparer = new();

        public async Task<List<HotelRoom>> CrawlAsync(IEnumerable<string> urls)
        {
            var rooms = new List<HotelRoom>();
            var lockObj = new object();

            // Config via environment variables
            var headlessEnv = Environment.GetEnvironmentVariable("CRAWLER_HEADLESS");
            var headless = !string.Equals(headlessEnv, "false", StringComparison.OrdinalIgnoreCase); // default true
            int maxConcurrency = int.TryParse(Environment.GetEnvironmentVariable("CRAWLER_CONCURRENCY"), out var c) ? Math.Max(1, c) : 4;
            var semaphore = new SemaphoreSlim(maxConcurrency);

            using var playwright = await Playwright.CreateAsync();

            var launchOptions = new BrowserTypeLaunchOptions
            {
                Headless = headless
            };

            // Optional proxy: set __PROXY_SERVER__ and optional __PROXY_USERNAME__/__PROXY_PASSWORD__
            var proxyServer = Environment.GetEnvironmentVariable("PROXY_SERVER");
            if (!string.IsNullOrWhiteSpace(proxyServer))
            {
                var proxy = new Proxy { Server = proxyServer };
                var proxyUser = Environment.GetEnvironmentVariable("PROXY_USERNAME");
                var proxyPass = Environment.GetEnvironmentVariable("PROXY_PASSWORD");
                if (!string.IsNullOrWhiteSpace(proxyUser)) proxy.Username = proxyUser;
                if (!string.IsNullOrWhiteSpace(proxyPass)) proxy.Password = proxyPass;
                launchOptions.Proxy = proxy;
            }

            // Launch browser with retry
            var browser = await RetryHelper.RetryAsync(async () => await playwright.Chromium.LaunchAsync(launchOptions), maxRetries: 3, delayMilliseconds: 2000);
            await using (browser)
            {
                var tasks = urls.Select(async url =>
                {
                    await semaphore.WaitAsync();
                    try
                    {
                        IBrowserContext context = null;
                        IPage page = null;
                        try
                        {
                            context = await browser.NewContextAsync(new BrowserNewContextOptions
                            {
                                UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36",
                                ViewportSize = new ViewportSize { Width = 1280, Height = 800 }
                            });

                            page = await context.NewPageAsync();

                            // small human-like interaction
                            await page.Mouse.MoveAsync(200, 300);
                            await page.Mouse.ClickAsync(200, 300);
                            await Task.Delay(Random.Shared.Next(300, 1200));

                            // Retry navigation with increasing timeout, and use NetworkIdle for dynamic pages
                            var navigated = await RetryHelper.RetryAsync(async () =>
                            {
                                // increase navigation timeout
                                await page.GotoAsync(url, new PageGotoOptions
                                {
                                    Timeout = 120000,
                                    WaitUntil = WaitUntilState.NetworkIdle
                                });
                                // wait a bit to allow further JS-rendered content to settle
                                await page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions { Timeout = 30000 });
                                return true;
                            }, maxRetries: 3, delayMilliseconds: 1000);

                            if (!navigated)
                            {
                                Console.WriteLine($"[ERROR] Failed to navigate to {url}");
                                await CaptureDebugArtifactsAsync(page, url);
                                return;
                            }

                            // Prepare the page (handles some date interactions)
                            await RetryHelper.RetryAsync(async () =>
                            {
                                await _preparer.TryPreparePageAsync(page);
                                // small delay after preparations
                                await Task.Delay(Random.Shared.Next(300, 900));
                                return true;
                            }, maxRetries: 2, delayMilliseconds: 700);

                            // Extract rooms (allow one retry)
                            var extracted = await RetryHelper.RetryAsync(async () => await _extractor.ExtractRoomsAsync(page, url), maxRetries: 2, delayMilliseconds: 800);

                            lock (lockObj)
                            {
                                rooms.AddRange(extracted);
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"[ERROR] {url}: {ex.Message}");
                            if (page != null)
                                await CaptureDebugArtifactsAsync(page, url);
                        }
                        finally
                        {
                            try { if (page != null) await page.CloseAsync(); } catch { }
                            try { if (context != null) await context.CloseAsync(); } catch { }
                        }
                    }
                    finally
                    {
                        semaphore.Release();
                        await Task.Delay(Random.Shared.Next(100, 400));
                    }
                }).ToArray();

                await Task.WhenAll(tasks);
            }

            return rooms;
        }

        private static async Task CaptureDebugArtifactsAsync(IPage page, string url)
        {
            try
            {
                var safeName = MakeSafeFilename(new Uri(url).Host + "_" + DateTime.UtcNow.ToString("yyyyMMdd_HHmmss"));
                Directory.CreateDirectory("debug");
                var screenshotPath = Path.Combine("debug", safeName + ".png");
                var htmlPath = Path.Combine("debug", safeName + ".html");

                try
                {
                    await page.ScreenshotAsync(new PageScreenshotOptions { Path = screenshotPath, FullPage = true });
                    Console.WriteLine($"[DEBUG] Screenshot saved: {screenshotPath}");
                }
                catch (Exception sx)
                {
                    Console.WriteLine($"[DEBUG] Screenshot failed: {sx.Message}");
                }

                try
                {
                    var content = await page.ContentAsync();
                    await File.WriteAllTextAsync(htmlPath, content);
                    Console.WriteLine($"[DEBUG] Page HTML saved: {htmlPath}");
                }
                catch (Exception hx)
                {
                    Console.WriteLine($"[DEBUG] Save HTML failed: {hx.Message}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DEBUG] Capture artifacts failed: {ex.Message}");
            }
        }

        private static string MakeSafeFilename(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }
    }
}

