using Microsoft.Playwright;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HotelCrawler
{
    public class PagePreparer
    {
        public async Task TryPreparePageAsync(IPage page)
        {
            try
            {
                Console.WriteLine("[PREPARE] Trying to prepare page...");

                // Klikni na polje za datum
                await page.ClickAsync("input[name='startDate']");
                await page.WaitForSelectorAsync(".DayPicker-Day");

                // Izaberi prvi dostupan dan
                var days = await page.QuerySelectorAllAsync(".DayPicker-Day:not(.DayPicker-Day--disabled)");
                if (days.Count > 0)
                {
                    await days[0].ClickAsync();
                    await Task.Delay(500);
                }

                // Klikni na dugme "Check Availability"
                var checkButton = await page.QuerySelectorAsync("button:has-text('Check Availability')");
                if (checkButton != null)
                {
                    await checkButton.ClickAsync();
                    await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
                    Console.WriteLine("[PREPARE] Clicked check button.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PREPARE] Skipped prep: {ex.Message}");
            }
        }


    }
}
