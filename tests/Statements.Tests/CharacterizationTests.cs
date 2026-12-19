using Statements.Contracts;
using Statements.Legacy;
using Statements.Modern;

namespace Statements.Tests;

/// <summary>
/// Characterisation tests: written against the legacy code first, then used to prove the
/// rebuilt version returns the same statements. Any difference must be a deliberate fix.
/// </summary>
public class CharacterizationTests
{
    private static StatementBuilder Modern(Uri baseAddress) => new(new BillingClient(new HttpClient { BaseAddress = baseAddress }));

    [Fact]
    public async Task Modern_statements_match_legacy_for_every_customer()
    {
        await using var billing = await TestBillingServer.StartAsync(customers: 50);
        var legacy = new LegacyStatementBuilder(billing.BaseAddress.ToString());
        var modern = Modern(billing.BaseAddress);

        foreach (var customerId in billing.Data.Customers.Keys)
        {
            var before = legacy.BuildStatement(customerId)!;
            var after = (await modern.BuildAsync(customerId, CancellationToken.None))!;

            Assert.Equal(before.CustomerName, after.CustomerName);
            Assert.Equal(before.Currency, after.Currency);
            Assert.Equal(before.Invoices.Select(i => i.InvoiceId), after.Invoices.Select(i => i.InvoiceId));

            // Row amounts agree to the cent, except where the legacy double maths rounded wrongly.
            foreach (var (b, a) in before.Invoices.Zip(after.Invoices))
            {
                Assert.InRange(Math.Abs(b.Net - a.Net), 0m, 0.01m);
                Assert.InRange(Math.Abs(b.Tax - a.Tax), 0m, 0.01m);
            }

            // The deliberate fix: modern totals always equal the sum of the rows.
            Assert.Equal(after.Invoices.Sum(i => i.Gross), after.Total);
            Assert.Equal(after.Subtotal + after.Tax, after.Total);
        }
    }

    [Fact]
    public async Task Unknown_customer_returns_null_in_both_versions()
    {
        await using var billing = await TestBillingServer.StartAsync(customers: 5);

        Assert.Null(new LegacyStatementBuilder(billing.BaseAddress.ToString()).BuildStatement("C9999"));
        Assert.Null(await Modern(billing.BaseAddress).BuildAsync("C9999", CancellationToken.None));
    }

    [Fact]
    public async Task Modern_makes_two_calls_where_legacy_makes_one_per_invoice()
    {
        await using var billing = await TestBillingServer.StartAsync(customers: 5);
        var invoices = billing.Data.InvoicesByCustomer["C0001"].Count;

        billing.ResetCount();
        new LegacyStatementBuilder(billing.BaseAddress.ToString()).BuildStatement("C0001");
        var legacyCalls = billing.RequestCount;

        billing.ResetCount();
        await Modern(billing.BaseAddress).BuildAsync("C0001", CancellationToken.None);
        var modernCalls = billing.RequestCount;

        Assert.Equal(2 + invoices, legacyCalls);
        Assert.Equal(2, modernCalls);
    }
}
