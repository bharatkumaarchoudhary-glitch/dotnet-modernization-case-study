namespace Statements.Contracts;

public sealed record Customer(string Id, string Name, string Currency);

public sealed record InvoiceLine(string Description, decimal Quantity, decimal UnitPrice, decimal TaxRate);

public sealed record Invoice(string Id, string CustomerId, DateOnly IssuedOn, IReadOnlyList<InvoiceLine> Lines);

public sealed record StatementLine(string InvoiceId, DateOnly IssuedOn, decimal Net, decimal Tax, decimal Gross);

public sealed record Statement(
    string CustomerId,
    string CustomerName,
    string Currency,
    IReadOnlyList<StatementLine> Invoices,
    decimal Subtotal,
    decimal Tax,
    decimal Total);

/// <summary>Builds a customer's account statement from the billing system.</summary>
public interface IStatementBuilder
{
    /// <returns>The statement, or <c>null</c> if the customer does not exist.</returns>
    Task<Statement?> BuildAsync(string customerId, CancellationToken cancellationToken);
}
