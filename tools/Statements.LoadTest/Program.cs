using System.Diagnostics;
using Statements.Contracts;
using Statements.Legacy;
using Statements.LoadTest;
using Statements.Modern;

// One tool, three roles, each run as its own process so they do not share a thread pool:
//   billing  - fake billing API with fixed latency per call
//   service  - the statement API, using the legacy or the modern builder
//   load     - closed-loop load generator that reports throughput and latency percentiles
// See run-benchmark.sh for the full sequence.

var role = args.FirstOrDefault() ?? "help";

switch (role)
{
    case "billing":
        await RunBillingAsync();
        break;
    case "service":
        await RunServiceAsync();
        break;
    case "load":
        await RunLoadAsync();
        break;
    default:
        Console.WriteLine("Usage: billing|service|load [options]. See run-benchmark.sh.");
        break;
}

async Task RunBillingAsync()
{
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls(Arg("--url", "http://127.0.0.1:6001"));
    var app = builder.Build();
    FakeBillingApi.Map(app, new FakeBillingData(), TimeSpan.FromMilliseconds(ArgInt("--latency-ms", 20)));
    await app.RunAsync();
}

async Task RunServiceAsync()
{
    var impl = Arg("--impl", "modern");
    var billingUrl = Arg("--billing", "http://127.0.0.1:6001/");

    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls(Arg("--url", "http://127.0.0.1:6002"));

    if (impl == "legacy")
    {
        builder.Services.AddSingleton<IStatementBuilder>(new LegacyStatementBuilder(billingUrl));
    }
    else
    {
        builder.Services.AddStatements(new Uri(billingUrl), TimeSpan.FromSeconds(10));
    }

    var app = builder.Build();
    app.MapGet("/statements/{customerId}", async (string customerId, IStatementBuilder statements, CancellationToken ct) =>
    {
        try
        {
            var statement = await statements.BuildAsync(customerId, ct);
            return statement is null ? Results.NotFound() : Results.Ok(statement);
        }
        catch (BillingUnavailableException)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    });

    Console.WriteLine($"Statement service ({impl}) listening.");
    await app.RunAsync();
}

async Task RunLoadAsync()
{
    var target = Arg("--target", "http://127.0.0.1:6002/");
    var concurrency = ArgInt("--concurrency", 64);
    var duration = TimeSpan.FromSeconds(ArgInt("--seconds", 20));
    var warmup = TimeSpan.FromSeconds(ArgInt("--warmup-seconds", 3));

    using var http = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = concurrency * 2 })
    {
        BaseAddress = new Uri(target),
        Timeout = TimeSpan.FromSeconds(30)
    };

    var latencies = new List<double>[concurrency];
    var errors = new int[concurrency];
    var measureFrom = Stopwatch.GetTimestamp() + (long)(warmup.TotalSeconds * Stopwatch.Frequency);
    var stopAt = measureFrom + (long)(duration.TotalSeconds * Stopwatch.Frequency);

    var workers = Enumerable.Range(0, concurrency).Select(w => Task.Run(async () =>
    {
        var random = new Random(w);
        latencies[w] = new List<double>();
        while (Stopwatch.GetTimestamp() < stopAt)
        {
            var customer = $"C{random.Next(1, 1001):D4}";
            var start = Stopwatch.GetTimestamp();
            bool ok;
            try
            {
                using var response = await http.GetAsync($"statements/{customer}");
                ok = response.IsSuccessStatusCode;
            }
            catch
            {
                ok = false;
            }

            var end = Stopwatch.GetTimestamp();
            if (start < measureFrom || end > stopAt)
            {
                continue;
            }

            if (ok)
            {
                latencies[w].Add((end - start) * 1000.0 / Stopwatch.Frequency);
            }
            else
            {
                errors[w]++;
            }
        }
    })).ToArray();

    await Task.WhenAll(workers);

    var all = latencies.SelectMany(l => l).OrderBy(x => x).ToArray();
    var errorCount = errors.Sum();
    double P(double p) => all.Length == 0 ? 0 : all[Math.Clamp((int)Math.Ceiling(p * all.Length) - 1, 0, all.Length - 1)];

    Console.WriteLine($"concurrency={concurrency} duration={duration.TotalSeconds}s");
    Console.WriteLine($"successful requests: {all.Length:N0}   errors: {errorCount:N0}");
    Console.WriteLine($"throughput: {all.Length / duration.TotalSeconds:N1} req/s");
    Console.WriteLine($"latency ms  p50={P(0.50):N0}  p95={P(0.95):N0}  p99={P(0.99):N0}  max={(all.Length > 0 ? all[^1] : 0):N0}");
}

string Arg(string name, string fallback)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}

int ArgInt(string name, int fallback) => int.TryParse(Arg(name, string.Empty), out var v) ? v : fallback;
