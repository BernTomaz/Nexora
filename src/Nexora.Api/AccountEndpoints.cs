using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Nexora.Domain.Accounts;
using Nexora.Infrastructure.Persistence;

namespace Nexora.Api;

internal static class AccountEndpoints
{
    private static readonly UserAccount DummyAccount = new() { Email = "", NormalizedEmail = "" };
    private static readonly string DummyHash = new PasswordHasher<UserAccount>()
        .HashPassword(DummyAccount, Guid.NewGuid().ToString());

    internal static void MapAccountEndpoints(this WebApplication app)
    {
        var accounts = app.MapGroup("/api/auth");
        accounts.MapGet("/session", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var token = antiforgery.GetAndStoreTokens(context).RequestToken;
            return Results.Ok(new
            {
                email = context.User.FindFirstValue(ClaimTypes.Email),
                csrfToken = token,
                canRegister = app.Environment.IsDevelopment()
            });
        });
        var mutations = accounts.MapGroup("")
            .WithMetadata(new RequestSizeLimitAttribute(8 * 1024))
            .AddEndpointFilter(ValidateAntiforgery);
        mutations.MapPost("/login", SignInAsync).RequireRateLimiting("account-access");
        mutations.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();

        if (app.Environment.IsDevelopment())
        {
            mutations.MapPost("/register", RegisterAsync).RequireRateLimiting("account-access");
        }
    }

    internal static async ValueTask<object?> ValidateAntiforgery(
        EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var context = invocation.HttpContext;
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        try
        {
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            return Results.Problem(statusCode: 400, title: "Token antifalsificação inválido.");
        }

        return await next(invocation);
    }

    private static async Task<IResult> RegisterAsync(
        Credentials credentials, NexoraDbContext db, IPasswordHasher<UserAccount> hasher, CancellationToken token)
    {
        var email = credentials.Email?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > 254 || !new EmailAddressAttribute().IsValid(email)
            || credentials.Password is not { Length: >= 12 and <= 128 } password || string.IsNullOrWhiteSpace(password))
        {
            return Results.Problem(statusCode: 400, title: "Informe um e-mail válido e uma senha de 12 a 128 caracteres.");
        }

        var normalizedEmail = email.ToUpperInvariant();
        if (await db.Users.AnyAsync(user => user.NormalizedEmail == normalizedEmail, token))
        {
            return Results.Conflict();
        }

        var account = new UserAccount { Email = email, NormalizedEmail = normalizedEmail };
        account.PasswordHash = hasher.HashPassword(account, password);
        db.Users.Add(account);
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Results.Conflict();
        }

        return Results.StatusCode(201);
    }

    private static async Task<IResult> SignInAsync(
        Credentials credentials, HttpContext context, NexoraDbContext db,
        IPasswordHasher<UserAccount> hasher, CancellationToken token)
    {
        var email = credentials.Email?.Trim();
        if (string.IsNullOrEmpty(email) || email.Length > 254
            || credentials.Password is not { Length: > 0 and <= 128 } password)
        {
            return Results.Unauthorized();
        }

        var normalizedEmail = email.ToUpperInvariant();
        var account = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == normalizedEmail, token);
        var verification = hasher.VerifyHashedPassword(account ?? DummyAccount, account?.PasswordHash ?? DummyHash, password);
        if (account is null || verification == PasswordVerificationResult.Failed)
        {
            return Results.Unauthorized();
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            account.PasswordHash = hasher.HashPassword(account, password);
            await db.SaveChangesAsync(token);
        }

        var identity = new ClaimsIdentity(
            [new(ClaimTypes.NameIdentifier, account.Id.ToString()), new(ClaimTypes.Email, account.Email)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return Results.NoContent();
    }

    private sealed record Credentials(string? Email, string? Password);
}
