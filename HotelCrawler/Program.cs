using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using static System.Net.WebRequestMethods;

public class Program
{
    public static async Task Main(string[] args)
    {
        var urls = new List<string>
        {
            "https://reservations.hotelgsanfrancisco.com/book/accommodations",
            //"https://www.hotelbeethoven.at/en/rooms/",
            "https://www.hotel-alexander.ch/en/rooms/room-overview",
            "https://www.hotel-alexander.ch/en/rooms-rates",
        };

        // allow passing extra urls on the command line
        if (args.Length > 0)
        {
            foreach (var a in args)
            {
                if (Uri.IsWellFormedUriString(a, UriKind.Absolute))
                    urls.Add(a);
            }
        }

        var crawler = new HotelCrawler.Crawler();
        try
        {
            var rooms = await crawler.CrawlAsync(urls);
            Console.WriteLine($"Total rooms found: {rooms.Count}");
            foreach (var room in rooms)
            {
                Console.WriteLine($"Hotel Room: {room.Name}, Price: {room.Price} {room.Currency}, URL: {room.Url}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[FATAL] Crawler failed: {ex.Message}");
        }
    }
}

