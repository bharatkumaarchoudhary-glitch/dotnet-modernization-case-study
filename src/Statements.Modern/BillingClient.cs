using System.Net;
using System.Net.Http.Json;
using Statements.Contracts;

namespace Statements.Modern;

/// <summary>The billing system answered with an error or could not be reached.</summary>
public sealed class BillingUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Typed client for the billing API. The HttpClient comes from IHttpClientFactory, so
/// connections are pooled and DNS changes are respected.
/// </summary>
public sealed class BillingClient(HttpClient http)
{
    public async Task<Customer?> GetCustomerAsync(string customerId, CancellationToken ct)
    {
        using var response = await SendAsync($"customers/{Uri.EscapeDataString(customerId)}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<Customer>(ct);
    }

    /// <summary>All invoices for a customer in one call (replaces one call per invoice).</summary>
    public async Task<IReadOnlyList<Invoice>> GetInvoicesAsync(string customerId, CancellationToken ct)
    {
        using var response = await SendAsync($"customers/{Uri.EscapeDataString(customerId)}/invoices", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return Array.Empty<Invoice>();
        }

        EnsureSuccess(response);
        return await response.Content.ReadFromJsonAsync<List<Invoice>>(ct) ?? new List<Invoice>();
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken ct)
    {
        try
        {
            return await http.GetAsync(path, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new BillingUnavailableException($"Billing API unreachable ({path}).", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new BillingUnavailableException($"Billing API timed out ({path}).", ex);
        }
    }

    private static void EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new BillingUnavailableException(
                $"Billing API returned {(int)response.StatusCode} for {response.RequestMessage?.RequestUri?.AbsolutePath}.");
        }
    }
}
