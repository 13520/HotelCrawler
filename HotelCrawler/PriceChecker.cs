using Microsoft.Playwright;
using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HotelCrawler
{
    public static class PriceChecker
    {
        private static readonly Regex PriceRegex = new(@"(?<currency>€|\$|CHF|USD|EUR|GBP|£)?\s?(?<amount>\d{1,3}(?:[.,]\d{1,3})?(?:[.,]\d{2})?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static async Task<bool> CheckUrlAsync(string url)
        {
            Console.WriteLine($"[CHECK] Scanning {url}");
            try
            {
                using var playwright = await Playwright.CreateAsync();
                await using var browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    Headless = true
                });

                var context = await browser.NewContextAsync(new BrowserNewContextOptions
                {
                    UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36",
                    ViewportSize = new ViewportSize { Width = 1280, Height = 800 }
                });

                var page = await context.NewPageAsync();
                await page.GotoAsync(url, new PageGotoOptions { Timeout = 60000, WaitUntil = WaitUntilState.DOMContentLoaded });

                // Get full visible text to maximize chance of detecting prices
                var bodyText = await page.EvaluateAsync<string>("() => document.body ? document.body.innerText : ''");
                if (string.IsNullOrWhiteSpace(bodyText))
                {
                    Console.WriteLine("[CHECK] No text content found on page.");
                    return false;
                }

                var found = false;
                foreach (Match m in PriceRegex.Matches(bodyText))
                {
                    found = true;
                    var idx = Math.Max(0, m.Index - 40);
                    var len = Math.Min(120, bodyText.Length - idx);
                    var snippet = bodyText.Substring(idx, len).Replace("\r", " ").Replace("\n", " ");
                    Console.WriteLine($"[PRICE] {m.Value.Trim()}  ... {snippet.Trim()}");
                }

                if (!found)
                    Console.WriteLine("[CHECK] No price-like patterns found.");

                await page.CloseAsync();
                await context.CloseAsync();
                return found;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[CHECK-ERROR] {url}: {ex.Message}");
                return false;
            }
        }
    }
}