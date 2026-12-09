using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Nexora.Domain.Accounts;
using Nexora.Domain.Libraries;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed partial class AccountLibraryTests
{
    [Theory]
    [InlineData(2601, HttpStatusCode.Conflict)]
    [InlineData(2627, HttpStatusCode.Conflict)]
    [InlineData(547, HttpStatusCode.InternalServerError)]
    public async Task RegistrationHandlesDatabaseConflicts(int number, HttpStatusCode expected)
    {
        using var factory = new AccountApiFactory
        {
            SaveInterceptor = new SqlFailure<UserAccount>(number)
        };
        using var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        var csrf = await GetCsrf(client, token);
        using var response = await Post(client, "/api/auth/register",
            new { email = "race@example.com", password = "Senha-local-2026" }, csrf, token);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(2601, HttpStatusCode.NoContent)]
    [InlineData(2627, HttpStatusCode.NoContent)]
    [InlineData(547, HttpStatusCode.InternalServerError)]
    public async Task IndexingHandlesConcurrentInsertConflict(int number, HttpStatusCode expected)
    {
        using var factory = new AccountApiFactory(true)
        {
            SaveInterceptor = new SqlFailure<DocumentIndex>(number)
        };
        using var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        await RegisterAndLogin(client, "alice@example.com", token);
        var csrf = await GetCsrf(client, token);
        using var library = await Post(client, "/api/libraries", new { name = "Acervo" }, csrf, token);
        var path = library.Headers.Location!.AbsolutePath;
        using var uploaded = await Upload(client, path + "/documents", "a.txt", [65], csrf, token);
        var doc = await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<JsonElement>(uploaded.Content, token);
        using var indexed = await Post(client, path + $"/documents/{doc.GetProperty("id").GetGuid()}/index", new { }, csrf, token);
        Assert.Equal(expected, indexed.StatusCode);
    }

    private sealed class SqlFailure<TEntity>(int number) : SaveChangesInterceptor where TEntity : class
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<TEntity>().Any(entry => entry.State == EntityState.Added))
                throw new DbUpdateException("Simulated SQL Server write failure", CreateSqlException(number));
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    // SqlClient exposes no public constructor for server errors. Keep provider-specific
    // fault injection in this test fixture rather than changing production exception handling.
    private static SqlException CreateSqlException(int number)
    {
        const BindingFlags nonPublic = BindingFlags.Instance | BindingFlags.NonPublic;
        var error = (SqlError)typeof(SqlError).GetConstructor(nonPublic, null,
            [typeof(int), typeof(byte), typeof(byte), typeof(string), typeof(string), typeof(string), typeof(int), typeof(Exception)], null)!
            .Invoke([number, (byte)1, (byte)14, "test", "Simulated server error", "", 1, null]);
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic, null, [], null)!;
        typeof(SqlErrorCollection).GetMethod("Add", nonPublic)!.Invoke(collection, [error]);
        return (SqlException)typeof(SqlException).GetConstructor(nonPublic, null,
            [typeof(string), typeof(SqlErrorCollection), typeof(Exception), typeof(Guid)], null)!
            .Invoke(["Simulated SQL Server error", collection, null, Guid.Empty]);
    }
}
