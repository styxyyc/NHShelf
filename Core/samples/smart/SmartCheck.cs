using System.Text;
using System.Text.Json;
using Shelf.Library;
using NativeShelf.Core;

Console.OutputEncoding = new UTF8Encoding(false);
if (!RustCore.Available) throw new Exception("Windows DLL hash check failed");
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
foreach (string line in File.ReadLines(args[0]))
{
    using var json = JsonDocument.Parse(line);
    var root = json.RootElement;
    var items = root.GetProperty("items").Deserialize<SmartItem[]>(options);
    var rule = root.GetProperty("rule").Deserialize<SmartRule>(options);
    try
    {
        Console.WriteLine(JsonSerializer.Serialize(SmartRules.Filter(items, rule)));
    }
    catch (JsonException) when (rule.State == "unknown")
    {
        Console.WriteLine("null");
    }
}
