using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using RabbitMQ.Client;
using System.Text;

namespace GitViewer.Api.RabbitMQ
{
    public class RabbitMQProducer : IAsyncDisposable, IMessageProducer
    {
        private readonly ILogger<RabbitMQProducer> _logger;
        private readonly ConnectionFactory _factory;
        private IConnection? _connection;
        private IChannel? _channel;
        private bool _initialized;

        private readonly string _connectionString;
        private readonly IHostEnvironment _environment;
        private readonly SemaphoreSlim _initializationSemaphore = new SemaphoreSlim(1, 1);

        public RabbitMQProducer(IOptions<RabbitMQSettings> settings, ILogger<RabbitMQProducer> logger, IHostEnvironment environment)
        {
            _connectionString = settings.Value.ConnectionString;
            _logger = logger;
            _environment = environment;

            _factory = new ConnectionFactory();

            if (_environment.IsDevelopment())
            {
                _factory.HostName = "localhost";
            }
            else
            {
                _factory.Uri = new Uri(_connectionString);
            }
        }

        private async Task EnsureIntializedAsync()
        {
            if (_initialized)
                return;

            await _initializationSemaphore.WaitAsync();
            try
            {
                if (!_initialized)
                {
                    _connection = await _factory.CreateConnectionAsync();
                    _channel = await _connection.CreateChannelAsync();

                await _channel.QueueDeclareAsync(
                        queue: "logs",
                        durable: true,
                        exclusive: false,
                        autoDelete: false,
                        arguments: null
                );

                    _initialized = true;
                    _logger.LogInformation("RabbitMQ Producer initialized.");
                }
            }
            finally
            {
                _initializationSemaphore.Release();
            }
        }

        public async Task SendMessage<T>(LogMessage<T> message)
        {
            await EnsureIntializedAsync();

            var channel = _channel ?? throw new InvalidOperationException("RabbitMQ channel has not been initialized.");

            var json = JsonConvert.SerializeObject(message);
            var body = Encoding.UTF8.GetBytes(json);

            await channel.BasicPublishAsync(exchange: "", routingKey: "logs", mandatory: false, body: body);

            _logger.LogInformation("Message sent to RabbitMQ.");
        }

        public async ValueTask DisposeAsync()
        {
            if (_channel != null)
            {
                await _channel.CloseAsync();
                await _channel.DisposeAsync();
                _initializationSemaphore.Dispose();
            }
            if (_connection != null)
            {
                await _connection.CloseAsync();
                await _connection.DisposeAsync();
                _initializationSemaphore.Dispose();
            }
            _logger.LogInformation("RabbitMQ Producer disposed.");
        }
    }
}
