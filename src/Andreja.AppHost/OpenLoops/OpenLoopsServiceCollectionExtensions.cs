using Andreja.Adapters.Identity.AspNetCore;
using Andreja.Adapters.Assistant.ExtensionsAi;
using Andreja.Adapters.Assistant.OpenAiCompatible;
using Andreja.Adapters.OpenLoops;
using Andreja.Adapters.PostgreSql;
using Andreja.AppHost.Hosting;
using Andreja.Modules.Assistant;
using Andreja.Modules.Identity;
using Andreja.Modules.ManualSkills;
using Andreja.Modules.OpenLoops;
using Andreja.Modules.Proposals;
using Andreja.Platform.Contracts.Assistant;
using Andreja.Platform.Contracts.Observability;
using Andreja.Platform.Contracts.OpenLoops;
using Andreja.Platform.Contracts.Proposals;
using Andreja.Platform.Contracts.Skills;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.AI;
using System.Net;

namespace Andreja.AppHost.OpenLoops;

public static class OpenLoopsServiceCollectionExtensions
{
    internal const string OpenAiValidationMessage =
        "The OpenAI-compatible provider requires an allowlisted endpoint, model, credential handle, absolute credential file mapping, disclosures, and bounded transport policy.";

    public static IServiceCollection AddAndrejaOpenLoops(
        this IServiceCollection services,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var section = configuration.GetSection(OpenLoopsOptions.SectionName);
        var openLoops = section.Get<OpenLoopsOptions>() ?? new();
        services.AddOptions<OpenLoopsOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .Validate(
                options => Uri.TryCreate(options.PublicOrigin, UriKind.Absolute, out var origin)
                    && origin.Scheme is "http" or "https",
                "The Open Loops public origin must be an absolute HTTP(S) URI.")
            .Validate(
                options => options.AssistantProvider is
                    "deterministic" or "openai-compatible" or "microsoft-extensions-ai",
                "The assistant provider must be deterministic, openai-compatible, or microsoft-extensions-ai.")
            .Validate(
                options => options.AssistantProvider != "openai-compatible"
                    || IsValidOpenAiConfiguration(options.OpenAiCompatible),
                OpenAiValidationMessage)
            .Validate(
                options => options.AssistantProvider != "microsoft-extensions-ai"
                    || IsValidExtensionsAiConfiguration(options.ExtensionsAi),
                "The Microsoft.Extensions.AI provider requires a loopback or approved HTTPS endpoint, model, disclosures, and bounded unit policy.")
            .ValidateOnStart();

        services.AddCascadingAuthenticationState();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.TryAddSingleton<
            ICircuitDelegationReplayStore,
            InMemoryCircuitDelegationReplayStore>();
        services.AddSingleton<
            ICircuitDelegationTokenService,
            CircuitDelegationTokenService>();
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddScheme<
                AuthenticationSchemeOptions,
                CircuitDelegationAuthenticationHandler>(
                CircuitDelegation.AuthenticationScheme,
                _ => { });
        services.AddAuthorizationBuilder()
            .AddPolicy(
                "andreja-user",
                policy => policy
                    .AddAuthenticationSchemes(
                        CircuitDelegation.AuthenticationScheme,
                        IdentityConstants.ApplicationScheme)
                    .RequireAuthenticatedUser());

        if (!openLoops.Enabled)
        {
            services.AddAuthentication()
                .AddCookie(IdentityConstants.ApplicationScheme);
            return services;
        }

        var operations = configuration
            .GetRequiredSection(AndrejaOperationsOptions.SectionName)
            .Get<AndrejaOperationsOptions>()
            ?? throw new InvalidOperationException("Andreja operations configuration is required.");

        if (operations.Database.Enabled)
        {
            var database = operations.Database;
            var connectionString = PostgreSqlServiceCollectionExtensions.BuildLocalConnectionString(
                database.Host,
                database.Port,
                database.Name,
                database.Username,
                database.PasswordFile);
            services.AddAndrejaIdentityPostgreSql(connectionString);
            services.AddAndrejaOpenLoopsPostgreSql();
            services.AddScoped<IDatabaseMigrationExecutor, EfDatabaseMigrationExecutor>();
            services.AddHealthChecks()
                .AddCheck<DatabaseMigrationReadinessHealthCheck>(
                    "database-migrations",
                    tags: ["ready"]);

            var identitySection = configuration.GetSection(LocalIdentityOptions.SectionName);
            if (!identitySection.Exists())
            {
                throw new InvalidOperationException(
                    "Andreja identity configuration is required when Open Loops is enabled.");
            }

            services.AddAndrejaLocalIdentity(identitySection);
        }
        else if (environment.IsDevelopment())
        {
            services.AddAuthentication(IdentityConstants.ApplicationScheme)
                .AddCookie(IdentityConstants.ApplicationScheme);
            services.AddScoped<ScopedTenantPrincipalContext>();
            services.AddScoped<ITenantPrincipalContextAccessor>(
                provider => provider.GetRequiredService<ScopedTenantPrincipalContext>());
            services.AddSingleton<IOpenLoopsTaskStore, InMemoryOpenLoopsTaskStore>();
            services.AddSingleton<InMemoryProposalStore>();
            services.AddSingleton<IProposalStore>(
                provider => provider.GetRequiredService<InMemoryProposalStore>());
            services.AddSingleton<IProposalAuditSink>(
                provider => provider.GetRequiredService<InMemoryProposalStore>());
        }
        else
        {
            throw new InvalidOperationException(
                "Open Loops requires PostgreSQL outside Development.");
        }

        services.TryAddSingleton<IControlPlaneTelemetry>(NullControlPlaneTelemetry.Instance);
        services.TryAddSingleton<InMemoryAssistantSessionAuditSink>();
        services.TryAddSingleton<IAssistantSessionAuditSink>(
            provider => provider.GetRequiredService<InMemoryAssistantSessionAuditSink>());
        services.TryAddSingleton<ILocalOpenLoopsImportParser, LocalOpenLoopsImportParser>();
        services.TryAddSingleton<IRecurringTaskScheduler, IcalRecurringTaskScheduler>();
        services.AddScoped<OpenLoopsTaskApplication>();
        services.AddScoped<ISkillHost>(
            provider => OpenLoopsSkill.CreateHost(
                provider.GetRequiredService<OpenLoopsTaskApplication>(),
                provider.GetRequiredService<IControlPlaneTelemetry>()));
        services.AddScoped<ManualSkillProposalService>();
        if (openLoops.AssistantProvider == "openai-compatible")
        {
            services.AddSingleton(provider =>
                CreateTransportPolicy(GetValidatedOpenAiOptions(provider)));
            services.AddSingleton<IAssistantCredentialStore>(provider =>
            {
                var options = GetValidatedOpenAiOptions(provider);
                return new FileAssistantCredentialStore(
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [options.CredentialHandle] = options.CredentialFile,
                    });
            });
            services.AddHttpClient<OpenAiCompatibleTransport>(client =>
                {
                    client.Timeout = Timeout.InfiniteTimeSpan;
                })
                .RedactLoggedHeaders(_ => true)
                .ConfigurePrimaryHttpMessageHandler(provider =>
                    CreateOpenAiHandler(
                        CreateProfile(GetValidatedOpenAiOptions(provider))));
            services.AddSingleton<IAssistantProvider>(provider =>
                CreateRuntimeProvider(
                    provider,
                    new OpenAiCompatibleAssistantAdapter(
                        CreateProfile(GetValidatedOpenAiOptions(provider)),
                        provider.GetRequiredService<OpenAiCompatibleTransport>())));
        }
        else if (openLoops.AssistantProvider == "microsoft-extensions-ai")
        {
            var hasPreRegisteredClient = services.Any(
                descriptor => descriptor.ServiceType == typeof(IChatClient));
            var extensionsAiEndpoint = new Uri(
                openLoops.ExtensionsAi.Endpoint,
                UriKind.Absolute);
            var usesOwnedLocalTransport =
                extensionsAiEndpoint.IsLoopback
                && extensionsAiEndpoint.Scheme == Uri.UriSchemeHttp;
            if (!usesOwnedLocalTransport && !hasPreRegisteredClient)
            {
                throw new InvalidOperationException(
                    "An explicitly registered IChatClient is required for HTTPS or non-loopback Extensions.AI transports.");
            }

            if (usesOwnedLocalTransport)
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(provider =>
                {
                    var extensionsAi = provider.GetRequiredService<IOptions<OpenLoopsOptions>>()
                        .Value
                        .ExtensionsAi;
                    var profile = CreateExtensionsAiProfile(extensionsAi);
                    return ExtensionsAiAssistantAdapter.CreateLocalChatClient(profile);
                });
            }

            services.AddSingleton<IAssistantProvider>(provider =>
            {
                var extensionsAi = provider.GetRequiredService<IOptions<OpenLoopsOptions>>()
                    .Value
                    .ExtensionsAi;
                return CreateRuntimeProvider(
                    provider,
                    new ExtensionsAiAssistantAdapter(
                        CreateExtensionsAiProfile(extensionsAi),
                        provider.GetRequiredService<IChatClient>(),
                        extensionsAi.ApprovedExternalTotalUnits));
            });
        }
        else
        {
            services.AddSingleton<IAssistantProvider>(provider =>
                CreateRuntimeProvider(
                    provider,
                    OpenLoopsSkill.CreateDeterministicProvider()));
        }

        services.AddScoped<OpenLoopsAssistantService>();

        services.AddHttpClient<IOpenLoopsApiClient, OpenLoopsApiClient>(
                (provider, client) =>
                {
                    var options = provider.GetRequiredService<IOptions<OpenLoopsOptions>>().Value;
                    client.BaseAddress = new Uri(options.PublicOrigin, UriKind.Absolute);
                    client.Timeout = GetApiClientTimeout(options);
                })
            .ConfigurePrimaryHttpMessageHandler(
                () => CreateSameOriginHandler(environment));
        return services;
    }

    public static HttpClientHandler CreateSameOriginHandler(
        IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var handler = new HttpClientHandler
        {
            UseCookies = false,
        };
        if (environment.IsDevelopment())
        {
            handler.ServerCertificateCustomValidationCallback =
                static (request, _, _, _) => request.RequestUri?.IsLoopback == true;
        }

        return handler;
    }

    internal static AssistantProviderProfile CreateProfile(
        OpenAiCompatibleProviderOptions options) =>
        OpenAiCompatibleAssistantAdapter.Validate(
            new(
                new Uri(options.Endpoint, UriKind.Absolute),
                options.Model,
                options.CredentialHandle,
                TimeSpan.FromSeconds(options.TimeoutSeconds),
                options.ProviderDisclosure,
                options.RetentionDisclosure,
                options.MaximumInputUnits,
                options.MaximumOutputUnits));

    private static AssistantRuntimeProvider CreateRuntimeProvider(
        IServiceProvider provider,
        IAssistantProvider assistantProvider) =>
        new(
            assistantProvider,
            provider.GetRequiredService<IAssistantSessionAuditSink>(),
            provider.GetRequiredService<TimeProvider>());

    internal static OpenAiCompatibleTransportPolicy CreateTransportPolicy(
        OpenAiCompatibleProviderOptions options) =>
        new(
            options.AllowedEndpoints
                .Select(endpoint => new Uri(endpoint, UriKind.Absolute))
                .ToArray(),
            options.MaximumResponseBodyBytes,
            options.MaximumRetries,
            TimeSpan.FromMilliseconds(options.RetryBaseDelayMilliseconds),
            options.ApprovedExternalTotalUnits);

    internal static AssistantProviderProfile CreateExtensionsAiProfile(
        ExtensionsAiProviderOptions options) =>
        ExtensionsAiAssistantAdapter.ValidateProfile(
            new(
                new Uri(options.Endpoint, UriKind.Absolute),
                options.Model,
                "credential://assistant/microsoft-extensions-ai",
                TimeSpan.FromSeconds(options.TimeoutSeconds),
                options.ProviderDisclosure,
                options.RetentionDisclosure,
                options.MaximumInputUnits,
                options.MaximumOutputUnits));

    internal static SocketsHttpHandler CreateOpenAiHandler(
        AssistantProviderProfile profile) =>
        new()
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = profile.Timeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };

    internal static TimeSpan GetApiClientTimeout(OpenLoopsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.AssistantProvider switch
        {
            "openai-compatible" =>
                TimeSpan.FromSeconds(options.OpenAiCompatible.TimeoutSeconds),
            "microsoft-extensions-ai" =>
                TimeSpan.FromSeconds(options.ExtensionsAi.TimeoutSeconds),
            _ => TimeSpan.FromSeconds(30),
        };
    }

    private static OpenAiCompatibleProviderOptions GetValidatedOpenAiOptions(
        IServiceProvider provider) =>
        provider.GetRequiredService<IOptions<OpenLoopsOptions>>()
            .Value
            .OpenAiCompatible;

    private static bool IsValidOpenAiConfiguration(
        OpenAiCompatibleProviderOptions options)
    {
        if (options is null
            || string.IsNullOrWhiteSpace(options.Endpoint)
            || !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint)
            || options.AllowedEndpoints is null
            || options.AllowedEndpoints.Length == 0
            || string.IsNullOrWhiteSpace(options.CredentialFile)
            || !Path.IsPathFullyQualified(options.CredentialFile)
            || options.TimeoutSeconds is < 1 or > 300
            || options.MaximumInputUnits <= 0
            || options.MaximumOutputUnits <= 0
            || options.MaximumResponseBodyBytes is < 1024 or > 16 * 1024 * 1024
            || options.MaximumRetries is < 0 or > 5
            || options.RetryBaseDelayMilliseconds is < 0 or > 5000
            || options.ApprovedExternalTotalUnits < 0)
        {
            return false;
        }

        try
        {
            var profile = CreateProfile(options);
            var canonicalEndpoints = new List<string>(options.AllowedEndpoints.Length);
            foreach (var allowedEndpoint in options.AllowedEndpoints)
            {
                if (string.IsNullOrWhiteSpace(allowedEndpoint)
                    || !Uri.TryCreate(allowedEndpoint, UriKind.Absolute, out var allowedUri))
                {
                    return false;
                }

                canonicalEndpoints.Add(CanonicalEndpoint(allowedUri));
            }

            var reservationUnits = checked(
                options.MaximumInputUnits + options.MaximumOutputUnits);
            var budgetIsValid = endpoint.IsLoopback
                || options.ApprovedExternalTotalUnits == 0
                || options.ApprovedExternalTotalUnits >= reservationUnits;
            return budgetIsValid
                && canonicalEndpoints.Distinct(StringComparer.Ordinal).Count()
                    == canonicalEndpoints.Count
                && canonicalEndpoints.Any(canonical =>
                    string.Equals(
                        canonical,
                        CanonicalEndpoint(profile.Endpoint),
                        StringComparison.Ordinal));
        }
        catch (Exception exception) when (
            exception is ArgumentException or OverflowException)
        {
            return false;
        }
    }

    internal static bool IsValidExtensionsAiConfiguration(
        ExtensionsAiProviderOptions options)
    {
        if (options is null
            || string.IsNullOrWhiteSpace(options.Endpoint)
            || !Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint)
            || endpoint.Scheme != Uri.UriSchemeHttps
                && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)
            || string.IsNullOrWhiteSpace(options.Model)
            || options.TimeoutSeconds is < 1 or > 300
            || options.MaximumInputUnits <= 0
            || options.MaximumOutputUnits <= 0
            || options.ApprovedExternalTotalUnits < 0)
        {
            return false;
        }

        try
        {
            var profile = CreateExtensionsAiProfile(options);
            var reservation = checked(
                options.MaximumInputUnits + options.MaximumOutputUnits);
            return profile.Endpoint.IsLoopback
                || options.ApprovedExternalTotalUnits >= reservation
                    && !IsLoopbackOnlyDisclosure(
                        options.ProviderDisclosure,
                        options.RetentionDisclosure);
        }
        catch (Exception exception) when (
            exception is ArgumentException or UriFormatException or OverflowException)
        {
            return false;
        }
    }

    private static string CanonicalEndpoint(Uri endpoint)
    {
        OpenAiCompatibleAssistantAdapter.Validate(
            new(
                endpoint,
                "validation",
                "credential://validation/handle",
                TimeSpan.FromSeconds(1),
                "validation",
                "validation",
                1,
                1));
        return endpoint.GetComponents(
            UriComponents.SchemeAndServer | UriComponents.Path,
            UriFormat.UriEscaped).TrimEnd('/');
    }

    internal static bool IsLoopbackOnlyDisclosure(
        string providerDisclosure,
        string retentionDisclosure) =>
        string.Equals(
                providerDisclosure,
                "An operator-managed local IChatClient receives the submitted task request.",
                StringComparison.Ordinal)
            || string.Equals(
                retentionDisclosure,
                "For the loopback profile, content remains on the operator-controlled host.",
                StringComparison.Ordinal);
}
