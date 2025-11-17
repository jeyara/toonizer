using System.Text.Json;
using Toonizer;

Console.WriteLine("== Basic Encoding ==");

var purchaseOrder = new
{
    orderId = 3812,
    customer = new
    {
        name = "Ada Lovelace",
        email = "ada@example.com",
    },
    items = new[]
    {
        new { sku = "WID-001", qty = 1, price = 9.99m },
        new { sku = "GAD-002", qty = 3, price = 4.5m },
    },
};

var defaultToon = Toon.Encode(purchaseOrder);
Console.WriteLine(defaultToon);

Console.WriteLine();
Console.WriteLine("== Key Folding & Pipe Delimiter ==");

var folded = Toon.Encode(
    purchaseOrder,
    new ToonEncodeOptions
    {
        KeyFolding = KeyFoldingMode.Safe,
        FlattenDepth = 3,
        Delimiter = ToonDelimiter.Pipe,
    });
Console.WriteLine(folded);

Console.WriteLine();
Console.WriteLine("== Decoding with Path Expansion ==");

const string foldedDoc = """
order.id: 3812
order.customer.name: Ada Lovelace
order.customer.email: ada@example.com
order.items[2]{sku,qty,price}:
  WID-001,1,9.99
  GAD-002,3,4.5
""";

var decoded = Toon.Decode(
    foldedDoc,
    new ToonDecodeOptions
    {
        ExpandPaths = PathExpansionMode.Safe,
    });

var json = decoded?.ToJsonString(new JsonSerializerOptions
{
    WriteIndented = true,
});

Console.WriteLine(json);

Console.WriteLine();
Console.WriteLine("Examples complete.");
