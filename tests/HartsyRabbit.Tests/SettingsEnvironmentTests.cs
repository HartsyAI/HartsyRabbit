using HartsyRabbit.Configuration;
using HartsyRabbit.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace HartsyRabbit.Tests;

[Collection("MessageBusEnvironment")]
public sealed class SettingsEnvironmentTests
{
    private const string ScopeVar = "RABBITMQ_SCOPE_PER_MESSAGE";
    private const string ConcurrencyVar = "RABBITMQ_CONSUMER_DISPATCH_CONCURRENCY";

    private static MessageBusConfiguration BuildFromEnvironment()
    {
        ServiceCollection services = new();
        services.AddTypeSafeMessageBus(new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MessageBusConfiguration>>().Value;
    }

    private static void WithEnvironment(string? scope, string? concurrency, Action assert)
    {
        string? previousScope = Environment.GetEnvironmentVariable(ScopeVar);
        string? previousConcurrency = Environment.GetEnvironmentVariable(ConcurrencyVar);
        try
        {
            Environment.SetEnvironmentVariable(ScopeVar, scope);
            Environment.SetEnvironmentVariable(ConcurrencyVar, concurrency);
            assert();
        }
        finally
        {
            Environment.SetEnvironmentVariable(ScopeVar, previousScope);
            Environment.SetEnvironmentVariable(ConcurrencyVar, previousConcurrency);
        }
    }

    [Fact]
    public void Unset_Environment_Gives_Defaults()
    {
        WithEnvironment(null, null, () =>
        {
            MessageBusConfiguration config = BuildFromEnvironment();

            Assert.False(config.Site.ScopePerMessage);
            Assert.Equal(1, config.Site.ConsumerDispatchConcurrency);
        });
    }

    [Fact]
    public void Environment_Values_Are_Read()
    {
        WithEnvironment("true", "4", () =>
        {
            MessageBusConfiguration config = BuildFromEnvironment();

            Assert.True(config.Site.ScopePerMessage);
            Assert.Equal(4, config.Site.ConsumerDispatchConcurrency);
        });
    }

    [Fact]
    public void Out_Of_Range_Concurrency_Fails_Validation()
    {
        WithEnvironment(null, "0", () =>
        {
            Assert.Throws<InvalidOperationException>(() => BuildFromEnvironment());
        });
    }

    [Fact]
    public void Concurrency_Above_One_Without_Scope_Fails_Startup()
    {
        WithEnvironment(null, "4", () =>
        {
            Assert.Throws<InvalidOperationException>(() => BuildFromEnvironment());
        });
    }

    [Fact]
    public void Unparseable_Scope_Value_Fails_Startup()
    {
        WithEnvironment("yes", null, () =>
        {
            Assert.Throws<InvalidOperationException>(() => BuildFromEnvironment());
        });
    }

    [Fact]
    public void Unparseable_Concurrency_Value_Fails_Startup()
    {
        WithEnvironment(null, "many", () =>
        {
            Assert.Throws<InvalidOperationException>(() => BuildFromEnvironment());
        });
    }
}
