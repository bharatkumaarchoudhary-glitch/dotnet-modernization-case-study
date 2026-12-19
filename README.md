# .NET Modernization Case Study: 22x Throughput From the Same Hardware

A before-and-after rebuild of a typical legacy .NET service. The service builds a customer
account statement from a billing API. The legacy version is written the way much .NET Framework
code was: blocking calls, a new `HttpClient` per request, one call per invoice, money in
`double`, and errors swallowed. The modern version fixes each of these on .NET 8, and
characterisation tests prove it still returns the same statements.

## Results

Same machine (2-vCPU cloud VM), same fake billing API (20 ms per call, 8 invoices per customer),
64 concurrent clients for 20 seconds each, after a 3-second warm-up. Reproduce with `./run-benchmark.sh`.

| | Legacy | Modern | Change |
|---|---:|---:|---:|
| Throughput | 112 req/s | 2,530 req/s | **22.6x** |
| p50 latency | 235 ms | 25 ms | 9.4x faster |
| p95 latency | 521 ms | 31 ms | 16.8x faster |
| p99 latency | 3,315 ms | 35 ms | 95x faster |
| Billing API calls per statement | 10 | 2 | 5x fewer |
| Errors | 0 | 0 | |

Correctness, measured across 1,000 synthetic customers:

| | Legacy | Modern |
|---|---:|---:|
| Statements whose total does not equal the sum of their rows | **649** | 0 |
| Invoice rows off by a cent | **384** of 8,000 | 0 |

## What changed and why

| Legacy problem | Effect in production | Modern fix |
|---|---|---|
| `.Result` on every HTTP call | Each request holds a thread while it waits. Under load the thread pool runs out, new threads are added slowly, and p99 jumps to seconds. | `async`/`await` end to end; threads are released while waiting |
| One call for the invoice list, then one per invoice, one after another | Latency grows with the number of invoices (10 x 20 ms) | One batch call, run concurrently with the customer call |
| `new HttpClient()` per call | New TCP connection every time; socket exhaustion under load | Typed client from `IHttpClientFactory` with pooled connections |
| Money in `double`, banker's rounding, totals rounded from unrounded sums | Cents wrong on some rows; totals that do not add up | `decimal`, round half away from zero, totals summed from rounded rows |
| `catch (Exception) { return null; }` | An outage looks like "customer not found" | `404` for unknown customers, `BillingUnavailableException` mapped to `503` |
| No cancellation, no timeout | Abandoned requests keep working | `CancellationToken` throughout, client timeout, and the invoice call cancelled early when the customer does not exist |
| Calculation mixed with HTTP code | Hard to test | Pure `StatementCalculator` with unit tests |

## How it was done safely

1. **Characterisation tests first.** Before changing anything, tests recorded what the legacy
   code returns for every customer. The modern code had to match.
2. **Differences are deliberate.** The only allowed differences are the rounding fixes. The
   tests check that each row is within one cent of the legacy value, and that modern totals
   always add up.
3. **Same contract.** Both versions implement `IStatementBuilder`, so callers switch with one
   line of DI configuration. In a real migration this goes behind a feature flag and is rolled
   out gradually.
4. **Measured, not guessed.** The load test runs each service in its own process against the
   same fake billing API, so the numbers compare like with like.

## Run it

Requirements: .NET 8 SDK (Linux, macOS or WSL for the script).

```bash
dotnet test           # characterisation, calculation and failure-handling tests
./run-benchmark.sh    # legacy vs modern load test (about 1 minute)
CONCURRENCY=128 DURATION=30 ./run-benchmark.sh
```

## Project layout

```
src/Statements.Contracts    shared records and the IStatementBuilder interface
src/Statements.Legacy       the "before" code, kept unchanged for comparison
src/Statements.Modern       the "after" code: typed HttpClient, async builder, pure calculator
tools/Statements.LoadTest   fake billing API, statement service host and load generator
tests/Statements.Tests      xUnit tests
run-benchmark.sh            runs the same load against both versions
```

## What I would do next in a real migration

- Put the new builder behind a feature flag and compare outputs in production (shadow mode)
  before switching traffic
- Add retries with jitter and a circuit breaker on the billing client
- Add OpenTelemetry traces so the remaining 25 ms can be broken down per dependency
- Containerise and run on Kubernetes with readiness probes tied to billing API health

## Author

Bharat Kumar Choudhary · [Zerolock Systems](https://zerolocksystems.help) · hello@zerolocksystems.help

I help teams move legacy .NET systems to modern .NET without breaking what already works.

## License

MIT
