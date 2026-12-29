using System.ClientModel;
using System.ClientModel.Primitives;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using Azure.Identity;
using Elastic.Ingest.Elasticsearch;
using Elastic.Ingest.Elasticsearch.DataStreams;
using Elastic.Serilog.Sinks;
using Elastic.Transport;
using Manuals;
using Manuals.Controllers;
using Manuals.Extensions;
using Manuals.HealthChecks;
using Manuals.Logging;
using Manuals.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Azure;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenAI.Responses;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using StackExchange.Redis;

Log.Logger = new LoggerConfiguration().WriteTo.Console().CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);
    Uri oidcAuthority = builder.Configuration.GetRequired<Uri>(SettingKeys.OidcAuthority),
        openAIEndpoint = builder.Configuration.GetRequired<Uri>(OpenAISettingKeys.Endpoint);
    var responsesClientOptions = new ResponsesClientOptions
    {
        Endpoint = new Uri($"{openAIEndpoint}{HostingConstants.OpenAIRoute}")
    };
    ResponsesClient responsesClient;
    var redisHost = builder.Configuration.GetRequired<string>(RedisSettingKeys.Host);
    var redisPort = builder.Configuration.GetRequired<int>(RedisSettingKeys.Port);
    var redisSsl = builder.Configuration.GetRequired<bool>(RedisSettingKeys.Ssl);
    var redisEndpoint = new DnsEndPoint(redisHost, redisPort);
    var configurationOptions = new ConfigurationOptions
    {
        Ssl = redisSsl,
        EndPoints = [redisEndpoint],
        DefaultDatabase = builder.Configuration.GetRequired<int>(RedisSettingKeys.Database)
    };
    configurationOptions.Password = builder.Configuration.GetRequired<string>(RedisSettingKeys.Password);
    configurationOptions.AbortOnConnectFail = false;
    if (builder.Environment.IsProduction())
    {
        var defaultAzureCredentialOptionsSection = builder.Configuration.GetRequiredSection(nameof(DefaultAzureCredentialOptions));
        var defaultAzureCredentialOptions = defaultAzureCredentialOptionsSection.Get<DefaultAzureCredentialOptions>() ?? throw new InvalidOperationException($"Invalid '{nameof(DefaultAzureCredentialOptions)}' section.");
        var tokenCredential = new DefaultAzureCredential(defaultAzureCredentialOptions);
        var bearerTokenPolicy = new BearerTokenPolicy(tokenCredential, HostingConstants.AzureAIScope);
        responsesClient = new ResponsesClient(bearerTokenPolicy, responsesClientOptions);
        Uri blobUri = builder.Configuration.GetRequired<Uri>(SettingKeys.BlobUri),
            dataProtectionKeyIdentifier = builder.Configuration.GetRequired<Uri>(SettingKeys.DataProtectionKeyIdentifier),
            elasticsearchNode = builder.Configuration.GetRequired<Uri>(SettingKeys.ElasticsearchNode);
        var applicationName = builder.Configuration.GetRequired<string>(SettingKeys.WebsiteSiteName);
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments(HostingConstants.HealthRoute, StringComparison.OrdinalIgnoreCase));
        builder.Logging.AddOpenTelemetry(openTelemetryLoggerOptions =>
        {
            openTelemetryLoggerOptions.IncludeFormattedMessage = true;
            openTelemetryLoggerOptions.IncludeScopes = true;
        });
        var elasticsearchUsername = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchUsername);
        var elasticsearchPassword = builder.Configuration.GetRequired<string>(SettingKeys.ElasticsearchPassword);
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider)
                .Enrich.WithProperty(nameof(IHostEnvironment.ApplicationName), applicationName)
                .WriteTo.Elasticsearch(
                    [elasticsearchNode],
                    elasticsearchSinkOptions =>
                    {
                        elasticsearchSinkOptions.DataStream = new DataStreamName(HostingConstants.LogDataStreamType, HostingConstants.LogDataStreamDataset, nameof(Manuals));
                        elasticsearchSinkOptions.BootstrapMethod = BootstrapMethod.Failure;
                        elasticsearchSinkOptions.TextFormatting.MapCustom = (ecsDocument, _) =>
                        {
                            ecsDocument.Service ??= new Elastic.CommonSchema.Service();
                            ecsDocument.Service.Name = applicationName;
                            return ecsDocument;
                        };
                    },
                    transportConfiguration =>
                    {
                        var header = new BasicAuthentication(elasticsearchUsername, elasticsearchPassword);
                        transportConfiguration.Authentication(header);
                    }))
            .AddOpenTelemetry()
            .ConfigureResource(resourceBuilder => resourceBuilder
                .AddService(applicationName, null, typeof(Program).Assembly.GetName().Version?.ToString() ?? HostingConstants.UnversionedAssembly)
                .AddAttributes(new Dictionary<string, object>
                {
                    [HostingConstants.DeploymentEnvironmentAttribute] = builder.Environment.EnvironmentName.ToLowerInvariant()
                }))
            .WithMetrics(meterProviderBuilder => meterProviderBuilder
                .AddMeter(HostingConstants.HostingMeterName)
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .WithTracing(tracerProviderBuilder => tracerProviderBuilder
                .SetSampler(new AlwaysOnSampler())
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddSource(Telemetry.SourceName)
                .AddRedisInstrumentation()
                .AddOtlpExporter(o => o.Endpoint = new Uri(builder.Configuration.GetRequired<string>(SettingKeys.AlloyEndpoint))))
            .Services
            .AddDataProtection()
            .SetApplicationName(applicationName)
            .PersistKeysToAzureBlobStorage(blobUri, tokenCredential)
            .ProtectKeysWithAzureKeyVault(dataProtectionKeyIdentifier, tokenCredential).Services
            .AddAzureClientsCore(true);
    }
    else
    {
        var openAIApiKey = builder.Configuration.GetRequired<string>(OpenAISettingKeys.ApiKey);
        var apiKeyCredential = new ApiKeyCredential(openAIApiKey);
        responsesClient = new ResponsesClient(apiKeyCredential, responsesClientOptions);
        builder.Services
            .AddSerilog((serviceProvider, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(serviceProvider))
            .AddDataProtection()
            .UseEphemeralDataProtectionProvider();
    }

    var muxer = await ConnectionMultiplexer.ConnectAsync(configurationOptions);
    var database = muxer.GetDatabase();
    builder.Services.AddSingleton<IConnectionMultiplexer>(muxer);
    builder.Services.AddSingleton(database);
    builder.Services.AddStackExchangeRedisCache(options =>
    {
        options.ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(muxer);
        options.InstanceName = RedisChatsService.CacheInstanceName;
    });
    builder.Services.AddHybridCache();
    builder.Services.AddSingleton(responsesClient);
    builder.Services.AddSingleton<Telemetry>();
    builder.Services.AddScoped<IChatsService, RedisChatsService>();
    builder.Services.AddControllers(options =>
    {
        options.SuppressAsyncSuffixInActionNames = false;
        var jsonFormatter = options.InputFormatters
            .OfType<SystemTextJsonInputFormatter>()
            .FirstOrDefault();
        jsonFormatter?.SupportedMediaTypes.Add(ChatsController.MergePatchContentType);
    });
    builder.Services.AddOpenApi();
    builder.Services.AddHealthChecks()
        .AddCheck<RedisHealthCheck>(RedisHealthCheck.Name, tags: [RedisHealthCheck.Tag]);
    builder.Services
        .AddAuthentication()
        .AddJwtBearer(jwtBearerOptions =>
        {
            jwtBearerOptions.Authority = oidcAuthority.ToString();
            jwtBearerOptions.TokenValidationParameters.ValidateAudience = false;
            jwtBearerOptions.MapInboundClaims = false;
        }).Services
        .AddAuthorizationBuilder()
        .AddPolicy(nameof(Manuals), policy =>
        {
            policy.RequireAuthenticatedUser();
            policy.RequireClaim(OpenIdConnectParameterNames.Scope, AuthorizationPolicies.ManualsScope);
        });
    builder.Services.Configure<ForwardedHeadersOptions>(forwardedHeadersOptions =>
    {
        forwardedHeadersOptions.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        forwardedHeadersOptions.KnownIPNetworks.Clear();
        forwardedHeadersOptions.KnownProxies.Clear();
    });

    var app = builder.Build();
    app.UseForwardedHeaders();
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = RequestLogLevel.Of;
        options.EnrichDiagnosticContext = (diagnosticContext, _) =>
        {
            if (Activity.Current is null)
            {
                return;
            }

            diagnosticContext.Set(nameof(Activity.TraceId), Activity.Current.TraceId.ToString());
            diagnosticContext.Set(nameof(Activity.SpanId), Activity.Current.SpanId.ToString());
        };
    });
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        app.UseHsts();
    }

    app.UseHttpsRedirection().UseAuthentication();
    app.Use((ctx, next) =>
    {
        CallerTrace.Tag(Activity.Current, ctx.User);
        return next(ctx);
    });
    app.UseAuthorization();
    app.Use((ctx, next) =>
    {
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            return next(ctx);
        }

        using (Serilog.Context.LogContext.PushProperty(HostingConstants.UserIdLogProperty, ctx.User.FindFirstValue(JwtRegisteredClaimNames.Sub)))
        using (Serilog.Context.LogContext.PushProperty(HostingConstants.UserEmailLogProperty, ctx.User.FindFirstValue(JwtRegisteredClaimNames.Email)))
        {
            return next(ctx);
        }
    });
    app.MapOpenApi();
    app.MapHealthChecks(HostingConstants.HealthRoute).DisableHttpMetrics();
    app.MapStaticAssets();
    app.MapControllers();
    await app.RunAsync();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, HostingConstants.TerminatedUnexpectedly);
}
finally
{
    await Log.CloseAndFlushAsync();
}
