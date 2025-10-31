using HotelCrawler.Models;
using Microsoft.Playwright;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HotelCrawler
{
    public class HotelExtractor
    {
        // Recognize common currency symbols and 3-letter currency codes
        private static readonly string[] CurrencySymbols = new[] { "€", "$", "CHF", "USD", "EUR", "GBP", "£", "JPY", "CAD", "AUD" };
        private static readonly Regex PriceRegex = new(@"(?<currency>€|\$|CHF|USD|EUR|GBP|£)?\s?(?<amount>\d{1,3}(?:[.,]\d{1,3})?(?:[.,]\d{2})?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Noise patterns to ignore
        private static readonly Regex NoiseRegex = new(@"(page not found|not found|error|number of nights|sunmontue|find out more|copyright|\b\d{6,}\b)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Common room-related keywords (multilingual) - used with word-boundary matching
        private static readonly string[] RoomKeywords = new[]
        {
            "room","suite","single","double","deluxe","studio","king","queen","rate","price","night",
            // multilingual
            "soba","zimmer","stanza","camera","habitacion","chambre","quarto","pokoj","rumah"
        };

        private static readonly Regex RoomKeywordRegex = new Regex(@"\b(" + string.Join("|", RoomKeywords.Select(Regex.Escape)) + @")\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        // Minimum numeric value to accept as price when no currency symbol is present
        private const double MinimumAmountWhenNoCurrency = 5.0;

        public async Task<List<HotelRoom>> ExtractRoomsAsync(IPage page, string url)
        {
            var rooms = new List<HotelRoom>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var locator = page.Locator("body *");
            int count = await locator.CountAsync();

            Console.WriteLine($"Scanning {count} elements on page: {url}");

            for (int i = 0; i < count; i++)
            {
                try
                {
                    var item = locator.Nth(i);

                    var text = await item.EvaluateAsync<string>("el => el instanceof HTMLElement ? el.innerText : ''");
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    text = Regex.Replace(text, @"\s+", " ").Trim();
                    if (text.Length < 2) continue;

                    var tag = await item.EvaluateAsync<string>("el => el instanceof HTMLElement ? el.tagName.toLowerCase() : ''");

                    var blacklist = new[] { "nav", "footer", "header", "script", "style", "svg", "noscript", "form", "input", "button", "meta", "link" };
                    if (blacklist.Contains(tag)) continue;

                    var width = await item.EvaluateAsync<int>("el => el instanceof HTMLElement ? Math.round(el.offsetWidth) : 0");
                    var height = await item.EvaluateAsync<int>("el => el instanceof HTMLElement ? Math.round(el.offsetHeight) : 0");
                    if (width == 0 && height == 0) continue;

                    if (NoiseRegex.IsMatch(text)) continue;

                    var match = PriceRegex.Match(text);
                    if (!match.Success) continue;

                    var rawAmount = match.Groups["amount"].Value;
                    var normalized = NormalizeAmount(rawAmount);
                    if (!double.TryParse(normalized, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var amountValue))
                        continue;

                    var currency = ExtractCurrency(match, text);
                    var hasCurrencySymbol = currency != "N/A";

                    if (!hasCurrencySymbol && amountValue < MinimumAmountWhenNoCurrency)
                        continue;

                    if (Regex.IsMatch(text, @"\d{5,}")) continue;

                    // Try to get a nearby heading for a better name
                    var heading = await item.EvaluateAsync<string>(@"el =>
                    {
                        try {
                            if (!(el instanceof HTMLElement)) return '';
                            let prev = el.previousElementSibling;
                            while(prev) {
                                if (/^H[1-6]$/i.test(prev.tagName) && prev.innerText) return prev.innerText.trim();
                                prev = prev.previousElementSibling;
                            }
                            let p = el.parentElement;
                            while(p) {
                                for(let i=1;i<=6;i++){
                                    const h = p.querySelector('h'+i);
                                    if(h && h.innerText) return h.innerText.trim();
                                }
                                p = p.parentElement;
                            }
                        } catch(e) {}
                        return '';
                    }");

                    string name;
                    if (!string.IsNullOrWhiteSpace(heading))
                    {
                        name = Truncate(heading, 80);
                    }
                    else
                    {
                        name = ExtractRoomNameFromContext(text, match.Index);
                    }

                    if (string.IsNullOrWhiteSpace(name)) name = "Room";

                    // Normalize name for checking (strip punctuation/numbers, collapse spaces)
                    var normalizedNameForCheck = Regex.Replace(name, @"[\d\W_]+", " ").Trim();

                    // Also check the local context around the price for keywords (±40 chars)
                    var contextWindow = GetContextWindow(text, match.Index, match.Length, 40);

                    bool nameHasKeyword = RoomKeywordRegex.IsMatch(normalizedNameForCheck);
                    bool contextHasKeyword = RoomKeywordRegex.IsMatch(contextWindow);

                    // Only accept if either the name itself looks like a room (keyword) OR the immediate context has a room keyword
                    if (!nameHasKeyword && !contextHasKeyword)
                    {
                        // not a room-related match; skip
                        continue;
                    }

                    var key = $"{name}|{normalized}|{currency}";
                    if (seen.Contains(key)) continue;
                    seen.Add(key);

                    Console.WriteLine($"[FOUND] name='{name}', price='{normalized}', currency='{currency}'");

                    rooms.Add(new HotelRoom
                    {
                        Name = name,
                        Price = normalized,
                        Currency = currency,
                        Url = url
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DEBUG] Element {i} skipped: {ex.Message}");
                    continue;
                }
            }

            return rooms;
        }

        private static string GetContextWindow(string text, int index, int length, int radius)
        {
            try
            {
                var start = Math.Max(0, index - radius);
                var end = Math.Min(text.Length, index + length + radius);
                var window = text.Substring(start, end - start);
                return Regex.Replace(window, @"\s+", " ").Trim();
            }
            catch
            {
                return text;
            }
        }

        private string NormalizeAmount(string amount)
        {
            if (amount.Contains('.') && amount.Contains(','))
            {
                if (amount.LastIndexOf('.') > amount.LastIndexOf(','))
                    amount = amount.Replace(",", "");
                else
                    amount = amount.Replace(".", "").Replace(',', '.');
            }
            else
            {
                amount = amount.Replace(",", ".");
            }
            amount = amount.Trim().TrimEnd('.');
            return amount;
        }

        private string ExtractCurrency(Match match, string text)
        {
            if (match.Groups["currency"].Success && !string.IsNullOrWhiteSpace(match.Groups["currency"].Value))
            {
                var c = match.Groups["currency"].Value.Trim();
                if (c == "€" || c.Equals("EUR", StringComparison.OrdinalIgnoreCase)) return "EUR";
                if (c == "$" || c.Equals("USD", StringComparison.OrdinalIgnoreCase)) return "USD";
                if (c.Equals("CHF", StringComparison.OrdinalIgnoreCase)) return "CHF";
                if (c == "£" || c.Equals("GBP", StringComparison.OrdinalIgnoreCase)) return "GBP";
                return c.ToUpperInvariant();
            }

            foreach (var sym in CurrencySymbols)
            {
                if (text.Contains(sym, StringComparison.OrdinalIgnoreCase))
                {
                    if (sym == "€" || sym.Equals("EUR", StringComparison.OrdinalIgnoreCase)) return "EUR";
                    if (sym == "$" || sym.Equals("USD", StringComparison.OrdinalIgnoreCase)) return "USD";
                    if (sym.Equals("CHF", StringComparison.OrdinalIgnoreCase)) return "CHF";
                    if (sym == "£" || sym.Equals("GBP", StringComparison.OrdinalIgnoreCase)) return "GBP";
                    return sym.ToUpperInvariant();
                }
            }

            return "N/A";
        }

        private string ExtractRoomNameFromContext(string text, int priceIndex)
        {
            var before = priceIndex > 0 ? text.Substring(0, Math.Min(priceIndex, 120)) : text;
            var parts = before.Split(new[] { '\n', '\r', '|', '•', '-', '–', '—' }, StringSplitOptions.RemoveEmptyEntries)
                              .Select(p => p.Trim())
                              .Where(p => p.Length > 0)
                              .ToArray();

            if (parts.Length > 0)
            {
                var preferred = parts.Reverse().FirstOrDefault(p => Regex.IsMatch(p, @"\b(room|suite|single|double|deluxe|studio|king|queen|rate|price|night|soba|zimmer|stanza)\b", RegexOptions.IgnoreCase));
                if (!string.IsNullOrEmpty(preferred)) return Truncate(preferred, 60);

                return Truncate(parts.Last(), 60);
            }

            var cleaned = Regex.Replace(text, @"\s+", " ").Trim();
            return Truncate(cleaned.Length > 80 ? cleaned.Substring(0, 80) : cleaned, 60);
        }

        private string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Length <= max ? s : s.Substring(0, max).Trim() + "...";
        }
    }
}
