using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using OddOddities.Application.DependencyInjection;
using OddOddities.Application.Pipeline;
using OddOddities.Domain.ValueObjects;
using OddOddities.Infrastructure.Data;
using OddOddities.Infrastructure.DependencyInjection;
using OddOddities.Infrastructure.Logging;
using OddOddities.Infrastructure.Middleware;
using OddOddities.Worker;
using OddOddities.Worker.HealthChecks;
using OddOddities.Worker.StartupTasks;
using Serilog;
using Serilog.Formatting.Compact;

var builder = WebApplication.CreateBuilder(args);

Log.Logger = new LoggerConfiguration()
    .ReadFrom.Configuration(builder.Configuration)
    .Enrich.FromLogContext()
    .Enrich.WithMachineName()
    .Enrich.WithEnvironmentName()
    .Destructure.With(new SensitiveDataDestructuringPolicy())
    .WriteTo.Console(new CompactJsonFormatter())
    .CreateLogger();

builder.Host.UseSerilog(dispose: true);

builder.Services.Configure<AppConfiguration>(
    builder.Configuration.GetSection(AppConfiguration.SectionName));

builder.Services.Configure<MinioConfiguration>(
    builder.Configuration.GetSection($"{AppConfiguration.SectionName}:MinIO"));

builder.Services.Configure<TokenEncryptionConfiguration>(
    builder.Configuration.GetSection($"{AppConfiguration.SectionName}:TokenEncryption"));

builder.Services.AddDbContext<OddOdditiesDbContext>(options =>
{
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
    options.UseNpgsql(connectionString, npgsqlOptions =>
    {
        npgsqlOptions.MigrationsAssembly(typeof(OddOdditiesDbContext).Assembly.FullName);
        npgsqlOptions.EnableRetryOnFailure(
            maxRetryCount: 3,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorCodesToAdd: null);
    });
});

builder.Services.AddHealthChecks()
    .AddNpgSql(
        builder.Configuration.GetConnectionString("DefaultConnection")!,
        name: "postgresql",
        failureStatus: HealthStatus.Unhealthy,
        tags: ["db", "ready"]);

builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices();

builder.Services.AddHostedService<ApplyMigrationsHostedService>();
builder.Services.AddHostedService<Worker>();

var app = builder.Build();

var minioConfig = app.Services.GetRequiredService<IOptions<MinioConfiguration>>().Value;
Log.Information(
    "MinIO config loaded: Endpoint={Endpoint}, Bucket={Bucket}, PublicEndpoint={PublicEndpoint}, HasAccessKey={HasAccessKey}",
    minioConfig.Endpoint, minioConfig.BucketName, minioConfig.PublicEndpoint, !string.IsNullOrEmpty(minioConfig.AccessKey));

app.UseMiddleware<GlobalExceptionMiddleware>();
app.MapHealthChecks("/health");

app.MapPost("/run", async (IPipelineRunner runner, CancellationToken ct) =>
{
    var result = await runner.RunAsync(ct);

    return result.Status switch
    {
        PipelineRunStatus.Success => Results.Ok(new
        {
            status = "Success",
            executionId = result.ExecutionId,
            message = "Pipeline executed successfully."
        }),
        PipelineRunStatus.AlreadyRunning => Results.Conflict(new
        {
            status = "AlreadyRunning",
            message = "Pipeline is currently running. Request ignored."
        }),
        PipelineRunStatus.Failed => Results.Json(
            new
            {
                status = "Failed",
                executionId = result.ExecutionId,
                message = $"Pipeline execution failed: {result.FailureReason}"
            },
            statusCode: StatusCodes.Status500InternalServerError),
        _ => Results.StatusCode(StatusCodes.Status500InternalServerError)
    };
});

await app.RunAsync();
