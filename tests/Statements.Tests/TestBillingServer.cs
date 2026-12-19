using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Statements.LoadTest;

namespace Statements.Tests;

/// <summary>The fake billing API on a random local port, counting the calls it receives.</summary>
public sealed class TestBillingServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private int _requests;

    private TestBillingServer(WebApplication app) => _app = app;

    public FakeBillingData Data { get; private set; } = null!;

    public Uri BaseAddress { get; private set; } = null!;

    public int RequestCount => Volatile.Read(ref _requests);

    public void ResetCount() => Interlocked.Exchange(ref _requests, 0);

    public static async Task<TestBillingServer> StartAsync(int customers = 50)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        var app = builder.Build();
        var server = new TestBillingServer(app) { Data = new FakeBillingData(customers) };
        app.Use(async (context, next) =>
        {
            Interlocked.Increment(ref server._requests);
            await next(context);
        });
        FakeBillingApi.Map(app, server.Data, TimeSpan.Zero);

        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server.BaseAddress = new Uri(address.TrimEnd('/') + "/");
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}
