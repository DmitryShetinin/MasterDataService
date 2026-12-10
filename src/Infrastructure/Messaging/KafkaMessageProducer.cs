using Application.Interfaces;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Infrastructure.Messaging
{
    public class KafkaMessageProducer : IMessageProducer
    {
        private readonly IProducer<string, string> _producer;
        private readonly ILogger<KafkaMessageProducer> _logger;

        public KafkaMessageProducer(ProducerConfig config, ILogger<KafkaMessageProducer> logger)
        {
            _logger = logger;
            _producer = new ProducerBuilder<string, string>(config)
                .SetLogHandler((_, msg) =>
                    _logger.LogDebug("Kafka log [{Name}]: {Message}", msg.Name, msg.Message))
                .SetErrorHandler((_, err) =>
                    _logger.LogWarning("Kafka error: {Reason}", err.Reason))
                .Build();
            _logger.LogInformation("Kafka producer initialized: {BootstrapServers}", config.BootstrapServers);
        }

        public async Task ProduceAsync(string topic, string key, string message, CancellationToken cancellationToken)
        {
            var result = await _producer.ProduceAsync(topic,
                new Message<string, string> { Key = key, Value = message }, cancellationToken);

            _logger.LogInformation("Kafka message published to {Topic} [partition={Partition}, offset={Offset}]",
                topic, result.Partition.Value, result.Offset.Value);
        }
    }
}