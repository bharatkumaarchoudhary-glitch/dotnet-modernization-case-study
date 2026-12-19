using System.Text.Json;
using Statements.Contracts;

namespace Statements.Legacy;

/// <summary>
/// The "before" picture: written the way much .NET Framework 4.x service code was.
/// Kept unchanged so the rebuilt version can be compared with it and tested against it.
///
/// Problems, in order of impact:
///  1. Blocks a thread on every HTTP call (.Result), so under load the thread pool starves
///     and latency explodes.
///  2. N+1 calls: one request for the invoice list, then one per invoice, made one after
///     another.
///  3. A new HttpClient per call: a new connection every time, and socket exhaustion under load.
///  4. Money calculated in double and rounded with banker's rounding, so totals can be a
///     cent off and do not always equal the sum of the rows.
///  5. Every failure (customer not found, billing system down, bad JSON) becomes null,
///     so callers cannot tell "no such customer" from "outage".
/// </summary>
public class LegacyStatementBuilder : IStatementBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly string _baseUrl;

    public LegacyStatementBuilder(string baseUrl)
    {
        _baseUrl = baseUrl.EndsWith("/") ? baseUrl : baseUrl + "/";
    }

    public Task<Statement?> BuildAsync(string customerId, CancellationToken cancellationToken) =>
        Task.FromResult(BuildStatement(customerId));

    public Statement? BuildStatement(string customerId)
    {
        try
        {
            var customer = Get<Customer>("customers/" + customerId);
            if (customer == null)
            {
                return null;
            }

            var invoiceIds = Get<string[]>("customers/" + customerId + "/invoice-ids");
            var lines = new List<StatementLine>();
            double subtotal = 0;
            double tax = 0;

            foreach (var invoiceId in invoiceIds!)
            {
                var invoice = Get<Invoice>("invoices/" + invoiceId)!;
                double net = 0;
                double invoiceTax = 0;
                foreach (var line in invoice.Lines)
                {
                    var amount = (double)line.Quantity * (double)line.UnitPrice;
                    net += amount;
                    invoiceTax += amount * (double)line.TaxRate;
                }

                lines.Add(new StatementLine(
                    invoice.Id,
                    invoice.IssuedOn,
                    (decimal)Math.Round(net, 2),
                    (decimal)Math.Round(invoiceTax, 2),
                    (decimal)Math.Round(net + invoiceTax, 2)));

                subtotal += net;
                tax += invoiceTax;
            }

            return new Statement(
                customer.Id,
                customer.Name,
                customer.Currency,
                lines,
                (decimal)Math.Round(subtotal, 2),
                (decimal)Math.Round(tax, 2),
                (decimal)Math.Round(subtotal + tax, 2));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private T? Get<T>(string path)
    {
        var client = new HttpClient();
        var response = client.GetAsync(_baseUrl + path).Result;
        if (!response.IsSuccessStatusCode)
        {
            return default;
        }

        var json = response.Content.ReadAsStringAsync().Result;
        return JsonSerializer.Deserialize<T>(json, JsonOptions);
    }
}
