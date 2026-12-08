// dev-seed [host url]: demo menu and staff for a local POS (see README). Default host: http://localhost:5000/.
using CoffeeShop.DevSeed;

var url = new Uri(args.Length > 0 ? args[0].TrimEnd('/') + "/" : "http://localhost:5000/");
using var api = new HttpClient { BaseAddress = url };
var created = await PosDemo.SeedAsync(api);
Console.WriteLine($"Demo data in place at {url} ({created} requests accepted). Staff PINs: {string.Join(", ", PosDemo.Staff.Select(s => $"{s.Name} ({s.Role}) {s.Pin}"))}");
return 0;
