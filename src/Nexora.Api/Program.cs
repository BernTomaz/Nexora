using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Threading.RateLimiting;
using Nexora.Api;
using Nexora.Application.Ai;
using Nexora.Domain.Accounts;
using Nexora.Infrastructure.Ai;
using Nexora.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Nexora");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException("Configure ConnectionStrings__Nexora before starting the API.");
}

builder.Services.AddDbContext<NexoraDbContext>(options => options.UseSqlServer(connectionString));
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("sqlserver");
builder.Services.AddScoped<IPasswordHasher<UserAccount>, PasswordHasher<UserAccount>>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "Nexora.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(2);
    options.SlidingExpiration = false;
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.SuppressReadingTokenFromFormBody = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("account-access", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

// Both the authenticated library search and the development chat use the local Ollama client.
{
    var ollama = builder.Configuration.GetSection("Ollama");
    var address = new Uri(ollama["BaseUrl"] ?? "http://localhost:11434");
    if (address.Scheme is not ("http" or "https"))
    {
        throw new InvalidOperationException("Ollama:BaseUrl must be an HTTP or HTTPS URL.");
    }

    var model = ollama["Model"] ?? "qwen2.5:1.5b";
    var embeddingModel = ollama["EmbeddingModel"] ?? "embeddinggemma";
    var timeoutSeconds = ollama.GetValue("TimeoutSeconds", 60);
    if (string.IsNullOrWhiteSpace(model) || model.Length > 128 || string.IsNullOrWhiteSpace(embeddingModel)
        || embeddingModel.Length > 128 || timeoutSeconds is < 1 or > 600)
    {
        throw new InvalidOperationException("Configure the Ollama models and a timeout between 1 and 600 seconds.");
    }

    builder.Services.AddHttpClient("Ollama", client =>
    {
        client.BaseAddress = address;
        client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
    });
    builder.Services.AddTransient<ILocalChat>(services =>
        new OllamaChat(services.GetRequiredService<IHttpClientFactory>().CreateClient("Ollama"), model));
    builder.Services.AddTransient(services =>
        new OllamaEmbeddings(services.GetRequiredService<IHttpClientFactory>().CreateClient("Ollama"), embeddingModel));
}

var app = builder.Build();

app.UseExceptionHandler();
app.UseRateLimiter();
app.MapAccountEndpoints();
app.MapLibraryEndpoints();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

if (app.Environment.IsDevelopment())
{
    app.MapPost("/api/dev/chat", OllamaChatEndpoint.ReplyAsync)
        .WithMetadata(new RequestSizeLimitAttribute(16 * 1024));
}

app.Run();

public partial class Program { }
