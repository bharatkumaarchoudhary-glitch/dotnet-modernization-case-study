using System.Net;
using Statements.Contracts;
using Statements.Legacy;
using Statements.Modern;

namespace Statements.Tests;

public class StatementCalculatorTests
{
    private static readonly Customer Acme = new("C1", "Acme LLC", "USD");

    [Fact]
    public void Rounds_half_cents_away_from_zero()
    {
        // 1 x 0.125 = 0.125: banker's rounding would give 0.12, a customer expects 0.13.
        var invoice = new Invoice("I1", "C1", new DateOnly(2026, 1, 1), [new InvoiceLine("Item", 1, 0.125m, 0m)]);

        var statement = StatementCalculator.Calculate(Acme, [invoice]);

        Assert.Equal(0.13m, statement.Invoices[0].Net);
    }

    [Fact]
    public void Totals_always_equal_the_sum_of_the_rows()
    {
        var invoices = Enumerable.Range(1, 3).Select(i => new Invoice(
            $"I{i}", "C1", new DateOnly(2026, 1, i), [new InvoiceLine("Item", 1, 10.005m, 0.0825m)]));

        var statement = StatementCalculator.Calculate(Acme, invoices);

        Assert.Equal(statement.Invoices.Sum(r => r.Net), statement.Subtotal);
        Assert.Equal(statement.Invoices.Sum(r => r.Tax), statement.Tax);
        Assert.Equal(statement.Invoices.Sum(r => r.Gross), statement.Total);
    }

    [Fact]
    public void Orders_invoices_by_date_then_id()
    {
        var statement = StatementCalculator.Calculate(Acme,
        [
            new Invoice("B", "C1", new DateOnly(2026, 2, 1), []),
            new Invoice("C", "C1", new DateOnly(2026, 1, 1), []),
            new Invoice("A", "C1", new DateOnly(2026, 2, 1), [])
        ]);

        Assert.Equal(["C", "A", "B"], statement.Invoices.Select(i => i.InvoiceId));
    }
}

public class FailureHandlingTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public async Task Modern_reports_a_billing_outage_instead_of_pretending_the_customer_is_missing()
    {
        var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)))
        {
            BaseAddress = new Uri("http://billing.test/")
        };
        var builder = new StatementBuilder(new BillingClient(http));

        await Assert.ThrowsAsync<BillingUnavailableException>(() => builder.BuildAsync("C0001", CancellationToken.None));
    }

    [Fact]
    public void Legacy_hides_an_outage_as_null()
    {
        // Nothing listens on this port: the legacy code swallows the failure.
        var legacy = new LegacyStatementBuilder("http://127.0.0.1:9/");

        Assert.Null(legacy.BuildStatement("C0001"));
    }

    [Fact]
    public async Task Modern_honours_cancellation()
    {
        var http = new HttpClient(new StubHandler(_ => throw new TaskCanceledException()))
        {
            BaseAddress = new Uri("http://billing.test/")
        };
        var builder = new StatementBuilder(new BillingClient(http));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAsync<TaskCanceledException>(() => builder.BuildAsync("C0001", cts.Token));
    }
}
