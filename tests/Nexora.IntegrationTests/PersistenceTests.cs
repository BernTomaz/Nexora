using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nexora.Infrastructure.Persistence;
using Xunit;

namespace Nexora.IntegrationTests;

public sealed class PersistenceTests
{
    [Theory]
    [InlineData(true, HttpStatusCode.OK, "Healthy")]
    [InlineData(false, HttpStatusCode.ServiceUnavailable, "Unhealthy")]
    public async Task ReadinessDependsOnDatabaseButLivenessDoesNot(bool reachable, HttpStatusCode status, string health)
    {
        using var factory = new HealthFactory(reachable);
        using var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        using var live = await client.GetAsync("/health/live", token);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("Healthy", await live.Content.ReadAsStringAsync(token));
        using var ready = await client.GetAsync("/health/ready", token);
        Assert.Equal(status, ready.StatusCode);
        Assert.Equal(health, await ready.Content.ReadAsStringAsync(token));
    }

    [Fact]
    public void MigrationsMatchCurrentModelAndGenerateSqlServerSchema()
    {
        using var db = CreateSqlContext();
        Assert.False(db.Database.HasPendingModelChanges());
        var sql = db.GetService<IMigrator>().GenerateScript();
        foreach (var table in new[] { "Users", "Libraries", "Documents", "DocumentIndexes", "Conversations", "Messages", "AgentExecutions" })
            Assert.Contains($"CREATE TABLE [nexora].[{table}]", sql);
        Assert.Contains("CREATE UNIQUE INDEX [IX_Users_NormalizedEmail]", sql);
        Assert.Contains("FOREIGN KEY ([OwnerId])", sql);
        Assert.Contains("FOREIGN KEY ([LibraryId])", sql);
        Assert.Contains("FOREIGN KEY ([DocumentId])", sql);
    }

    [Fact]
    public void MigrationsGenerateIdempotentDeploymentAndReverseInDependencyOrder()
    {
        using var db = CreateSqlContext();
        var migrator = db.GetService<IMigrator>();
        var sql = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        var migrations = db.Database.GetMigrations().ToArray();
        Assert.NotEmpty(migrations);
        foreach (var migration in migrations)
            Assert.Contains(migration, sql);
        Assert.Contains("IF NOT EXISTS", sql);

        var rollback = migrator.GenerateScript(migrations[^1], Migration.InitialDatabase);
        var lastPosition = -1;
        foreach (var table in new[] { "AgentExecutions", "Messages", "Conversations", "Libraries", "Users" })
        {
            var position = rollback.IndexOf($"DROP TABLE [nexora].[{table}]", StringComparison.Ordinal);
            Assert.True(position > lastPosition, $"Missing or out-of-order rollback for {table}");
            lastPosition = position;
        }
    }

    private static NexoraDbContext CreateSqlContext() =>
        new(new DbContextOptionsBuilder<NexoraDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=Nexora;Integrated Security=True")
            .Options);

    private sealed class HealthFactory(bool reachable) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Nexora",
                "Server=127.0.0.1,1;Database=Nexora;Integrated Security=True;Connect Timeout=1;ConnectRetryCount=0");
            builder.ConfigureServices(services =>
            {
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                if (!reachable) return;
                services.RemoveAll<IDbContextOptionsConfiguration<NexoraDbContext>>();
                services.AddDbContext<NexoraDbContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            });
        }
    }
}
