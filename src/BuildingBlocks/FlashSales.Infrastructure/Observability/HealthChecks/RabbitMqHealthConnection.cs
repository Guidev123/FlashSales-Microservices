using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using RabbitSharp.Options;

namespace FlashSales.Infrastructure.Observability.HealthChecks
{
    /// <summary>
    /// Long-lived connection used only by the RabbitMQ health check. RabbitSharp keeps its own
    /// connection internal, so the probe opens one from the same <c>BrokerOptions</c> section instead
    /// of connecting on every request (the health check registration is built per probe).
    /// </summary>
    internal sealed class RabbitMqHealthConnection(IConfiguration configuration) : IAsyncDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private IConnection? _connection;

        public async Task<IConnection> GetAsync()
        {
            // Automatic recovery re-opens a dropped connection by itself, so an existing one is
            // never replaced: a closed-but-recovering connection simply reports unhealthy.
            if (_connection is not null)
                return _connection;

            await _gate.WaitAsync();
            try
            {
                return _connection ??= await CreateConnectionAsync();
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<IConnection> CreateConnectionAsync()
        {
            var options = configuration.GetSection(nameof(BrokerOptions)).Get<BrokerOptions>()
                ?? throw new InvalidOperationException($"Configuration section '{nameof(BrokerOptions)}' is missing.");

            var factory = new ConnectionFactory
            {
                UserName = options.Username,
                Password = options.Password,
                VirtualHost = options.VirtualHost,
                AutomaticRecoveryEnabled = true,
                ClientProvidedName = $"{options.ClientProvidedName ?? "flash-sales"}.health-check"
            };

            var endpoints = options.Hosts.Select(entry =>
            {
                var separator = entry.LastIndexOf(':');
                var hasPort = separator > 0 && entry.IndexOf(':') == separator;
                var host = hasPort ? entry[..separator] : entry;
                var port = hasPort ? int.Parse(entry[(separator + 1)..]) : options.Port;

                return new AmqpTcpEndpoint(host, port, new SslOption
                {
                    Enabled = options.UseSsl,
                    ServerName = options.SslServerName ?? host
                });
            }).ToList();

            return await factory.CreateConnectionAsync(endpoints);
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null)
                await _connection.DisposeAsync();

            _gate.Dispose();
        }
    }
}
