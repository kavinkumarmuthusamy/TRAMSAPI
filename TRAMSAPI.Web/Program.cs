using System.IO.Compression;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using TRAMSAPI.Application;
using TRAMSAPI.Application.Common.Caching;
using TRAMSAPI.Application.DTOs.Common;
using TRAMSAPI.Application.DTOs.System;
using TRAMSAPI.Application.Interfaces;
using TRAMSAPI.Application.Serialization;
using TRAMSAPI.Infrastructure;
using TRAMSAPI.Infrastructure.Persistence;
using TRAMSAPI.Web.Common;
using TRAMSAPI.Web.HostedServices;
using TRAMSAPI.Web.Middleware;
using TRAMSAPI.Web.Serialization;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
var baseLocalSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.Local.json");
if (File.Exists(baseLocalSettings))
{
    builder.Configuration.AddJsonFile(baseLocalSettings, optional: true, reloadOnChange: true);
}

// Add services to the container.
builder.Services.AddControllers(options =>
    {
        options.ModelBinderProviders.Insert(0, new DateOnlyModelBinderProvider());
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new DateOnlyJsonConverter());
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid input." : e.ErrorMessage)
                .Distinct()
                .ToList();

            var message = errors.FirstOrDefault() ?? "Validation failed.";
            var response = ApiResponse.Fail(
                message,
                StatusCodes.Status400BadRequest,
                errors,
                context.HttpContext.TraceIdentifier);

            return new BadRequestObjectResult(response);
        };
    });

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new DateOnlyJsonConverter());
});

builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
    options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat(new[]
    {
        "application/json",
        "text/json"
    });
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});
builder.Services.Configure<GzipCompressionProviderOptions>(options =>
{
    options.Level = CompressionLevel.Fastest;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddEndpointsApiExplorer();

// Swagger with JWT Bearer & dd-MM-yyyy DateOnly format support
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "TRAMSAPI", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT Bearer token only (without Bearer prefix)"
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
    c.MapType<DateOnly>(() => new OpenApiSchema
    {
        Type = "string",
        Format = "date",
        Example = new OpenApiString("28-11-2026")
    });
});

// Application & Infrastructure Dependency Injection
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUser>();
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddHostedService<BackgroundAuditHostedService>();
builder.Services.AddHostedService<DatabaseWarmupHostedService>();
builder.Services.AddHostedService<AiRetentionHostedService>();
builder.Services.AddHostedService<AiKeepAliveHostedService>();

// Configure Rate Limiting (Protects Login from brute force attacks)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            ApiResponse.Fail(
                "Too many login attempts. Please wait 1 minute before trying again.",
                StatusCodes.Status429TooManyRequests,
                traceId: context.HttpContext.TraceIdentifier),
            cancellationToken: token);
    };

    options.AddPolicy("LoginLimiter", httpContext =>
    {
        var ipAddress = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ipAddress, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0
        });
    });

    options.AddPolicy("AiLimiter", httpContext =>
    {
        var userKey = httpContext.User.FindFirst("user_id")?.Value
                      ?? httpContext.Connection.RemoteIpAddress?.ToString()
                      ?? "anonymous";
        var limit = builder.Configuration.GetValue("AiSettings:ChatRateLimitPerMinute", 20);
        return RateLimitPartition.GetFixedWindowLimiter(userKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(5, limit),
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 2
        });
    });
});

// Configure JWT Authentication
var jwtSecret = builder.Configuration["JwtSettings:Secret"] ?? "TRAMS_SUPER_SECRET_JWT_SIGNING_KEY_2026_MIN_32_CHARS!";
var jwtIssuer = builder.Configuration["JwtSettings:Issuer"] ?? "TRAMSAPI";
var jwtAudience = builder.Configuration["JwtSettings:Audience"] ?? "TRAMSAPI.Clients";

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
        ValidateIssuer = true,
        ValidIssuer = jwtIssuer,
        ValidateAudience = true,
        ValidAudience = jwtAudience,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };

    // Standardized 401 Unauthorized & 403 Forbidden JSON formatting
    options.Events = new JwtBearerEvents
    {
        OnChallenge = async context =>
        {
            context.HandleResponse();
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/json";

            var isExpired = context.AuthenticateFailure is SecurityTokenExpiredException;
            var message = isExpired
                ? "Your session has expired. Please log in again."
                : "Access denied. A valid Bearer token is required to access this resource.";

            await context.Response.WriteAsJsonAsync(
                ApiResponse.Fail(message, StatusCodes.Status401Unauthorized, traceId: context.HttpContext.TraceIdentifier));
        },
        OnForbidden = async context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            context.Response.ContentType = "application/json";

            await context.Response.WriteAsJsonAsync(
                ApiResponse.Fail(
                    "You do not have the required permissions to access this resource.",
                    StatusCodes.Status403Forbidden,
                    traceId: context.HttpContext.TraceIdentifier));
        }
    };
});

builder.Services.AddAuthorization();

var app = builder.Build();

// 1. CORS must run before HTTPS redirection, compression, exception handling, rate limiting, and auth
//    so preflight (OPTIONS) and error responses always carry CORS headers.
app.UseCors("AllowAll");
app.UseResponseCompression();

// 2. Global Exception Middleware & Standardized Empty Error Responses (404/405/415)
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseStatusCodePages(async statusContext =>
{
    var response = statusContext.HttpContext.Response;
    if (response.HasStarted || response.ContentLength.HasValue || !string.IsNullOrEmpty(response.ContentType))
    {
        return;
    }

    var customMessage = response.StatusCode switch
    {
        StatusCodes.Status400BadRequest => "The submitted request is invalid. Please review your input and try again.",
        StatusCodes.Status401Unauthorized => "Access denied. A valid Bearer token is required to access this resource.",
        StatusCodes.Status403Forbidden => "You do not have permission to access this resource.",
        StatusCodes.Status404NotFound => "The requested API endpoint could not be found.",
        StatusCodes.Status405MethodNotAllowed => "This HTTP method is not supported for the requested endpoint.",
        StatusCodes.Status408RequestTimeout => "The request timed out before completing. Please try again.",
        StatusCodes.Status415UnsupportedMediaType => "Unsupported media type. Please send JSON or multipart/form-data.",
        _ => "Unable to process your request right now. Please try again."
    };

    response.ContentType = "application/json";
    await response.WriteAsJsonAsync(
        ApiResponse.Fail(customMessage, response.StatusCode, traceId: statusContext.HttpContext.TraceIdentifier));
});

// Configure the HTTP request pipeline.
// if (app.Environment.IsDevelopment())
// {
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "TRAMSAPI v1");
    });
// }
// else
// {
    // app.UseHttpsRedirection();
// }

// 3. Rate Limiting Middleware
app.UseRateLimiter();

// 4. Authentication & Authorization Middleware
app.UseAuthentication();

// 4. Real-time Account Status Validation Middleware
app.UseMiddleware<ActiveAccountValidationMiddleware>();

// 5. Authorization Middleware
app.UseAuthorization();

// Health check endpoint to verify database connectivity, seed data, and optionally wake TRAMSAI
app.MapGet("/api/health", async (
    ApplicationDbContext db,
    IMemoryCache cache,
    IAiKeepAliveMonitor aiKeepAlive,
    bool wakeAi = false,
    CancellationToken ct = default) =>
{
    var adminUser = await db.Users
        .AsNoTracking()
        .OrderBy(u => u.UserId)
        .Select(u => new { u.UserId, u.Name, u.Email, u.IsActive })
        .FirstOrDefaultAsync(ct);

    var tableCount = cache.TryGetValue<IReadOnlyList<TableListDto>>(CacheKeys.TableListAll(), out var tables) && tables != null
        ? tables.Count
        : await db.TablesList.AsNoTracking().CountAsync(ct);

    var aiStatus = wakeAi
        ? await aiKeepAlive.TriggerPublicWakeIfStaleAsync(ct)
        : aiKeepAlive.GetSnapshot();

    return Results.Ok(new
    {
        status = "Healthy",
        databaseConnected = true,
        totalTablesSeeded = tableCount,
        seededAdminUser = adminUser,
        aiKeepAlive = new
        {
            aiStatus.IsReachable,
            aiStatus.Status,
            aiStatus.LatencyMs,
            aiStatus.RagChunksLoaded,
            aiStatus.EnabledProviders,
            aiStatus.KeepAliveEnabled,
            aiStatus.IntervalMinutes,
            aiStatus.CheckedAtUtc,
            aiStatus.NextScheduledCheckUtc,
            aiStatus.TriggerSource
        }
    });
})
.WithName("HealthCheck")
.WithOpenApi();

// Map API Controllers
app.MapControllers();

app.Run();
