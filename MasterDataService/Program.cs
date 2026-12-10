using Application.Interfaces;
using Confluent.Kafka;
using Infrastructure.Messaging;
using Infrastructure.Outbox;
using Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Controllers + Swagger
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

 

// Kafka
var kafkaConfig = builder.Configuration.GetSection("Kafka").Get<ProducerConfig>()
    ?? new ProducerConfig
    {
        BootstrapServers = "localhost:9092",
        ClientId = "master-data-service"
    };
builder.Services.AddSingleton(kafkaConfig);

// Kafka producer — SINGLETON, не scoped!
builder.Services.AddSingleton<IMessageProducer, KafkaMessageProducer>();

// DbContext
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Repositories + Services
builder.Services.AddScoped(typeof(IRepository<>), typeof(GenericRepository<>));
builder.Services.AddScoped<IEquipmentService, EquipmentService>();


builder.Services.AddScoped<IOutboxWriter, OutboxWriter>();
builder.Services.AddHostedService<OutboxProcessor>();


// AutoMapper
builder.Services.AddAutoMapper(cfg => cfg.AddProfile<MappingProfile>());

var app = builder.Build();

Console.WriteLine($"ENV: {app.Environment.EnvironmentName}");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// HTTPS redirect только в проде (в контейнере https нет)
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.MapControllers();

app.Run();

public partial class Program;