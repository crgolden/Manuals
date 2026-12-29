namespace Manuals.HealthChecks;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

public sealed class RedisHealthCheck : IHealthCheck
{
    internal const string Name = "Redis";

    internal const string Tag = "cache";

    internal const int MaxAttempts = 2;

    private const string RedisAnswered = "PONG in";

    private const string Milliseconds = "ms";

    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly IConnectionMultiplexer _connectionMultiplexer;

    public RedisHealthCheck(IConnectionMultiplexer connectionMultiplexer)
    {
        _connectionMultiplexer = connectionMultiplexer;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        Exception lastException;
        var attempt = 0;
        do
        {
            attempt++;
            try
            {
                var database = _connectionMultiplexer.GetDatabase();
                var latency = await database.PingAsync();
                return HealthCheckResult.Healthy(HealthyDescription(latency.TotalMilliseconds));
            }
            catch (Exception ex)
            {
                lastException = ex;
                if (attempt < MaxAttempts)
                {
                    await Task.Delay(RetryDelay, cancellationToken);
                }
            }
        }
        while (attempt < MaxAttempts);

        return HealthCheckResult.Unhealthy(lastException.Message, lastException);
    }

    internal static string HealthyDescription(double latencyMilliseconds) =>
        $"{RedisAnswered} {latencyMilliseconds:F0}{Milliseconds}";
}
