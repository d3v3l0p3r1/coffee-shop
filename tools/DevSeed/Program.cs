// dev-seed [host url] [--orders N]: demo menu and staff for a local POS, optionally N paid demo orders for the barista
// display (see README). Default host: http://localhost:5000/.
using System.Globalization;
using CoffeeShop.DevSeed;

var orders = 0;
var rest = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--orders" && i + 1 < args.Length)
    {
        orders = int.Parse(args[++i], CultureInfo.InvariantCulture);
    }
    else
    {
        rest.Add(args[i]);
    }
}

var url = new Uri(rest.Count > 0 ? rest[0].TrimEnd('/') + "/" : "http://localhost:5000/");
using var api = new HttpClient { BaseAddress = url };
var created = await PosDemo.SeedAsync(api);
Console.WriteLine($"Demo data in place at {url} ({created} requests accepted). Staff PINs: {string.Join(", ", PosDemo.Staff.Select(s => $"{s.Name} ({s.Role}) {s.Pin}"))}");
string[] names = ["Ana", "Ben", "Chloe", "Dev", "Eli"];
for (var i = 0; i < orders; i++)
{
    var (_, number) = await PosDemo.PlaceOrderAsync(api, names[i % names.Length], toGo: i % 2 == 1, note: i % 3 == 0 ? "Warm it up" : null);
    Console.WriteLine($"Paid demo order #{number}");
}

return 0;
