using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using System.Text.Json.Serialization;
using ServerProgram = GrifballWebApp.Server.Program;

namespace GrifballWebApp.Integration.Test;

/// <summary>
/// TEMPORARY (the #747 experiment, removed before this PR is more than evidence): attaches variants of the OpenAPI
/// document to the test results, to tell what 3.2 does from what the generator does.
/// </summary>
[TestFixture]
[NonParallelizable]
public class OpenApiSpikeVariantsTests
{
    private sealed class VariantFactory(Dictionary<string, string?> settings, Action<IServiceCollection> configure)
        : WebApplicationFactory<ServerProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            foreach (var (key, value) in settings)
                builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
            {
                foreach (var hosted in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                    services.Remove(hosted);
                configure(services);
            });
        }
    }

    [Test]
    public async Task Attach_OpenApiVariants_Succeeds()
    {
        var connection = TestDatabase.ConnectionString(SetUpFixture.DatabaseContainer, $"OpenApiSpike_{Guid.NewGuid():N}");
        var settings = new Dictionary<string, string?>
        {
            ["Database:Provider"] = TestDatabase.Provider.ToString(),
            ["ConnectionStrings:GrifballWebApp"] = connection,
            ["ApplyMigrations"] = "true",
            ["CreateDatabase"] = "true",
            ["Preview:Enabled"] = "true",
        };
        try
        {
            Assert.That(connection, Is.Not.Empty);
            await Attach(settings, "openapi-3.1.json", "v1", services =>
                services.PostConfigure<OpenApiOptions>("v1", o => o.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1));
            await Attach(settings, "openapi-3.0.json", "v1", services =>
                services.PostConfigure<OpenApiOptions>("v1", o => o.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0));
            // The generator as it comes: its own names and shapes, minimal APIs' web-default JSON
            await Attach(settings, "openapi-stock.json", "stock", services =>
            {
                // Through a delegate, so the XML comment generator doesn't try to intercept the call
                Func<IServiceCollection, string, IServiceCollection> add = OpenApiServiceCollectionExtensions.AddOpenApi;
                add(services, "stock");
                services.PostConfigure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o =>
                {
                    o.SerializerOptions.NumberHandling = JsonNumberHandling.AllowReadingFromString;
                    foreach (var converter in o.SerializerOptions.Converters.OfType<JsonStringEnumConverter>().ToList())
                        o.SerializerOptions.Converters.Remove(converter);
                });
            });
        }
        finally
        {
            await TestDatabase.DropDatabase(connection, ifExists: true);
        }
    }

    private static async Task Attach(Dictionary<string, string?> settings, string file, string document, Action<IServiceCollection> configure)
    {
        await using var factory = new VariantFactory(settings, configure);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync($"/swagger/{document}/swagger.json");
        var body = await response.Content.ReadAsStringAsync();
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, file);
        await File.WriteAllTextAsync(path, response.IsSuccessStatusCode ? OpenApiSnapshot.Normalize(body) : $"{response.StatusCode}\n{body}");
        TestContext.AddTestAttachment(path);
        Assert.That(response.IsSuccessStatusCode, Is.True, $"{file}: {response.StatusCode}");
    }
}
