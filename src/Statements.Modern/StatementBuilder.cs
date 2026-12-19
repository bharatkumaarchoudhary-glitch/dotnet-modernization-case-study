using Microsoft.Extensions.DependencyInjection;
using Statements.Contracts;

namespace Statements.Modern;

/// <summary>
/// The "after" picture: async all the way down, two concurrent calls instead of N+1,
/// decimal money, and failures that say what went wrong.
/// </summary>
public sealed class StatementBuilder(BillingClient billing) : IStatementBuilder
{
    public async Task<Statement?> BuildAsync(string customerId, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Both calls run at the same time: total wait is the slower call, not the sum.
        var customerTask = billing.GetCustomerAsync(customerId, cts.Token);
        var invoicesTask = billing.GetInvoicesAsync(customerId, cts.Token);

        Customer? customer;
        try
        {
            customer = await customerTask;
        }
        catch
        {
            await cts.CancelAsync();
            await ObserveAsync(invoicesTask);
            throw;
        }

        if (customer is null)
        {
            // Unknown customer: no need to wait for the invoices.
            await cts.CancelAsync();
            await ObserveAsync(invoicesTask);
            return null;
        }

        var invoices = await invoicesTask;
        return StatementCalculator.Calculate(customer, invoices);
    }

    private static async Task ObserveAsync(Task task)
    {
        try
        {
            await task;
        }
        catch
        {
            // Cancelled or failed after we stopped caring about it; nothing to do.
        }
    }
}

/// <summary>Pure calculation, kept separate so it can be tested without any HTTP.</summary>
public static class StatementCalculator
{
    public static Statement Calculate(Customer customer, IEnumerable<Invoice> invoices)
    {
        var lines = invoices
            .OrderBy(i => i.IssuedOn)
            .ThenBy(i => i.Id, StringComparer.Ordinal)
            .Select(invoice =>
            {
                var net = Money(invoice.Lines.Sum(l => l.Quantity * l.UnitPrice));
                var tax = Money(invoice.Lines.Sum(l => l.Quantity * l.UnitPrice * l.TaxRate));
                return new StatementLine(invoice.Id, invoice.IssuedOn, net, tax, net + tax);
            })
            .ToList();

        // Totals are the sum of the rounded rows, so the statement always adds up.
        var subtotal = lines.Sum(l => l.Net);
        var totalTax = lines.Sum(l => l.Tax);
        return new Statement(customer.Id, customer.Name, customer.Currency, lines, subtotal, totalTax, subtotal + totalTax);
    }

    private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}

public static class StatementServiceCollectionExtensions
{
    public static IServiceCollection AddStatements(this IServiceCollection services, Uri billingBaseAddress, TimeSpan timeout)
    {
        services.AddHttpClient<BillingClient>(client =>
        {
            client.BaseAddress = billingBaseAddress;
            client.Timeout = timeout;
        });
        services.AddTransient<IStatementBuilder, StatementBuilder>();
        return services;
    }
}
