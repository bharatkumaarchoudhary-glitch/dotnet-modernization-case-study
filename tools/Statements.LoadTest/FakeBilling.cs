using Statements.Contracts;

namespace Statements.LoadTest;

/// <summary>Deterministic synthetic billing data: same seed, same customers and invoices.</summary>
public sealed class FakeBillingData
{
    public FakeBillingData(int customers = 1_000, int invoicesPerCustomer = 8, int seed = 7)
    {
        var random = new Random(seed);
        var products = new[] { "Screening package", "Drug test panel", "County criminal search", "Identity check", "Employment verification" };
        var rates = new[] { 0.00m, 0.05m, 0.0825m, 0.18m };

        for (var c = 1; c <= customers; c++)
        {
            var customerId = $"C{c:D4}";
            Customers[customerId] = new Customer(customerId, $"Customer {c:D4} LLC", c % 3 == 0 ? "EUR" : "USD");

            var invoices = new List<Invoice>();
            for (var i = 1; i <= invoicesPerCustomer; i++)
            {
                var lines = Enumerable.Range(0, random.Next(1, 5))
                    .Select(_ => new InvoiceLine(
                        products[random.Next(products.Length)],
                        random.Next(1, 40),
                        Math.Round((decimal)(random.NextDouble() * 90 + 5), 3),
                        rates[random.Next(rates.Length)]))
                    .ToList();

                var invoice = new Invoice($"{customerId}-INV{i:D2}", customerId, new DateOnly(2026, 1, 1).AddDays(i * 30), lines);
                invoices.Add(invoice);
                Invoices[invoice.Id] = invoice;
            }

            InvoicesByCustomer[customerId] = invoices;
        }
    }

    public Dictionary<string, Customer> Customers { get; } = new();

    public Dictionary<string, Invoice> Invoices { get; } = new();

    public Dictionary<string, List<Invoice>> InvoicesByCustomer { get; } = new();
}

public static class FakeBillingApi
{
    /// <summary>
    /// Maps the billing endpoints. Every call waits <paramref name="latency"/> to stand in
    /// for a real database and network hop.
    /// </summary>
    public static void Map(WebApplication app, FakeBillingData data, TimeSpan latency)
    {
        app.MapGet("/customers/{id}", async (string id) =>
        {
            await Task.Delay(latency);
            return data.Customers.TryGetValue(id, out var c) ? Results.Ok(c) : Results.NotFound();
        });

        app.MapGet("/customers/{id}/invoice-ids", async (string id) =>
        {
            await Task.Delay(latency);
            return data.InvoicesByCustomer.TryGetValue(id, out var list)
                ? Results.Ok(list.OrderBy(i => i.IssuedOn).ThenBy(i => i.Id, StringComparer.Ordinal).Select(i => i.Id))
                : Results.NotFound();
        });

        app.MapGet("/invoices/{id}", async (string id) =>
        {
            await Task.Delay(latency);
            return data.Invoices.TryGetValue(id, out var inv) ? Results.Ok(inv) : Results.NotFound();
        });

        app.MapGet("/customers/{id}/invoices", async (string id) =>
        {
            await Task.Delay(latency);
            return data.InvoicesByCustomer.TryGetValue(id, out var list) ? Results.Ok(list) : Results.NotFound();
        });
    }
}
