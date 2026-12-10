using Application.Interfaces;
using Application.Validators;
using Confluent.Kafka;
using FluentValidation;
using Infrastructure.Messaging;
using Infrastructure.Outbox;
using Infrastructure.Persistence;
using MasterDataService.Middleware;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Serilog;
using SharpGrip.FluentValidation.AutoValidation.Mvc.Extensions;

var builder = WebApplication.CreateBuilder(args);

// ─────────────────────────────────────────────────────────────
// Serilog — первым делом, чтобы ловить всё остальное
// ─────────────────────────────────────────────────────────────
builder.Host.UseSerilog((ctx, cfg) =>
    cfg.ReadFrom.Configuration(ctx.Configuration)
       .Enrich.FromLogContext()
       .Enrich.WithProperty("Application", "MasterDataService"));

builder.Services.Configure<HostOptions>(opts =>
{
    opts.BackgroundServiceExceptionBehavior = BackgroundServiceExceptionBehavior.Ignore;
});

// ─────────────────────────────────────────────────────────────
// Controllers + FluentValidation
//   ⚠️ AddFluentValidationAutoValidation() вызывается от IServiceCollection,
//      а НЕ от IMvcBuilder. Поэтому НЕ чейним его к AddControllers().
// ─────────────────────────────────────────────────────────────
builder.Services.AddControllers();
builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<EquipmentCreateDtoValidator>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// ─────────────────────────────────────────────────────────────
// Kafka producer (singleton, с таймаутами)
// ─────────────────────────────────────────────────────────────
var kafkaConfig = builder.Configuration.GetSection("Kafka").Get<ProducerConfig>()
    ?? new ProducerConfig { BootstrapServers = "localhost:9092", ClientId = "master-data-service" };

// Не блокироваться 5 минут, если Kafka мёртвая — падать через 5 сек
kafkaConfig.MessageTimeoutMs = 5000;
kafkaConfig.RequestTimeoutMs = 5000;
kafkaConfig.SocketTimeoutMs = 5000;
kafkaConfig.SocketKeepaliveEnable = true;

builder.Services.AddSingleton(kafkaConfig);
builder.Services.AddSingleton<IMessageProducer, KafkaMessageProducer>();

// ─────────────────────────────────────────────────────────────
// DbContext + репозитории + сервисы
// ─────────────────────────────────────────────────────────────
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped(typeof(IRepository<>), typeof(GenericRepository<>));
builder.Services.AddScoped<IEquipmentService, EquipmentService>();
builder.Services.AddScoped<IOutboxWriter, OutboxWriter>();
builder.Services.AddHostedService<OutboxProcessor>();

// AutoMapper
builder.Services.AddAutoMapper(cfg => cfg.AddProfile<MappingProfile>());

// ─────────────────────────────────────────────────────────────
// Health checks
//   postgres → tag "ready"  → /health/ready (K8s отключит pod)
//   kafka    → tag "kafka"  → /health/kafka (только алертинг)
// ─────────────────────────────────────────────────────────────
var connStr = builder.Configuration.GetConnectionString("DefaultConnection")!;
var kafkaBootstrap = builder.Configuration["Kafka:BootstrapServers"] ?? "localhost:9092";

var healthKafkaConfig = new ProducerConfig { BootstrapServers = kafkaBootstrap };
healthKafkaConfig.Set("log_level", "0");

builder.Services.AddHealthChecks()
    .AddNpgSql(connStr, name: "postgres", tags: new[] { "ready" })
    .AddKafka(healthKafkaConfig,
        name: "kafka",
        failureStatus: Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus.Unhealthy,
        tags: new[] { "kafka" },
        timeout: TimeSpan.FromSeconds(3));

var app = builder.Build();

// ─────────────────────────────────────────────────────────────
// Pipeline
// ─────────────────────────────────────────────────────────────
app.UseSerilogRequestLogging(opts =>
{
    opts.EnrichDiagnosticContext = (diag, ctx) =>
    {
        diag.Set("TraceId", ctx.TraceIdentifier);
    };
});

app.UseMiddleware<ExceptionHandlingMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// ─────────────────────────────────────────────────────────────
// Health endpoints
// ─────────────────────────────────────────────────────────────
app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = _ => false
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapHealthChecks("/health/kafka", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("kafka")
});

app.MapControllers();

app.Run();

public partial class Program;