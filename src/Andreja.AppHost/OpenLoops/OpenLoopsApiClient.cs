using Andreja.Api.Contracts.OpenLoops;
using Microsoft.AspNetCore.Components.Authorization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;

namespace Andreja.AppHost.OpenLoops;

public sealed class OpenLoopsApiClient : IOpenLoopsApiClient, IDisposable
{
    private static readonly TimeSpan DefaultStreamTimeout = TimeSpan.FromSeconds(30);
    private readonly HttpClient httpClient;
    private readonly AuthenticationStateProvider authenticationStateProvider;
    private readonly ICircuitDelegationTokenService tokenService;
    private string? antiforgeryToken;
    private string? antiforgeryCookie;

    internal TimeSpan StreamTimeout { get; init; } = DefaultStreamTimeout;

    internal TimeSpan RequestTimeout => httpClient.Timeout;

    internal TimeSpan EffectiveStreamTimeout =>
        RequestTimeout == Timeout.InfiniteTimeSpan
            ? StreamTimeout
            : RequestTimeout;

    public OpenLoopsApiClient(
        HttpClient httpClient,
        AuthenticationStateProvider authenticationStateProvider,
        ICircuitDelegationTokenService tokenService)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(authenticationStateProvider);
        ArgumentNullException.ThrowIfNull(tokenService);

        this.httpClient = httpClient;
        this.authenticationStateProvider = authenticationStateProvider;
        this.tokenService = tokenService;
        authenticationStateProvider.AuthenticationStateChanged += HandleAuthenticationStateChanged;
    }

    public void Dispose() =>
        authenticationStateProvider.AuthenticationStateChanged -=
            HandleAuthenticationStateChanged;

    public async Task<IReadOnlyList<TaskDto>> ListAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<TaskDto[]>(
            $"{OpenLoopsApi.RoutePrefix}/tasks",
            cancellationToken) ?? [];

    public async Task<IReadOnlyList<TaskDto>> ListAsync(
        string timeZoneId,
        CancellationToken cancellationToken = default) =>
        await GetAsync<TaskDto[]>(
            $"{OpenLoopsApi.RoutePrefix}/tasks?timeZoneId={Uri.EscapeDataString(timeZoneId)}",
            cancellationToken) ?? [];

    public async Task<AssistantProviderDto> GetProviderAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<AssistantProviderDto>(
            $"{OpenLoopsApi.RoutePrefix}/assistant/provider",
            cancellationToken)
        ?? throw new OpenLoopsApiException(
            "invalid-response",
            "The assistant provider response was empty.");

    public Task<AssistantTaskResponse> ProposeAsync(
        string message,
        CancellationToken cancellationToken = default) =>
        ProposeAsync(message, [], cancellationToken);

    public Task<AssistantTaskResponse> ProposeAsync(
        string message,
        IReadOnlyList<AssistantTurnDto> history,
        CancellationToken cancellationToken = default) =>
        SendAsync<AssistantTaskResponse>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/assistant/proposals",
            new AssistantTaskRequest
            {
                Message = message,
                History = history,
            },
            cancellationToken);

    public async IAsyncEnumerable<AssistantTaskStreamDto> ProposeStreamingAsync(
        string message,
        IReadOnlyList<AssistantTurnDto> history,
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken = default)
    {
        antiforgeryToken ??= await GetAntiforgeryTokenAsync(cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        deadline.CancelAfter(EffectiveStreamTimeout);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/assistant/proposals/stream")
        {
            Content = JsonContent.Create(new AssistantTaskRequest
            {
                Message = message,
                History = history,
            }),
        };
        request.Headers.Add(OpenLoopsApi.AntiforgeryHeader, antiforgeryToken);
        using var response = await SendAuthenticatedAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            deadline.Token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            antiforgeryToken = null;
        }

        await EnsureSuccessAsync(response, deadline.Token).ConfigureAwait(false);
        await using var stream = await response.Content
            .ReadAsStreamAsync(deadline.Token)
            .ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = await reader.ReadLineAsync(deadline.Token)
            .ConfigureAwait(false)) is not null)
        {
            if (!line.StartsWith("data: ", StringComparison.Ordinal))
            {
                continue;
            }

            var update = System.Text.Json.JsonSerializer.Deserialize<AssistantTaskStreamDto>(
                line[6..],
                System.Text.Json.JsonSerializerOptions.Web);
            if (update is not null)
            {
                yield return update;
                if (update.IsFinal)
                {
                    yield break;
                }
            }
        }

        throw new OpenLoopsApiException(
            "invalid-response",
            "The assistant stream ended before its terminal result.");
    }

    public async Task<LocalImportResponse> ImportLocalAsync(
        string fileName,
        string contentType,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName)
            || string.IsNullOrWhiteSpace(contentType)
            || content.IsEmpty
            || content.Length > 1024 * 1024)
        {
            throw new OpenLoopsApiException(
                "invalid-import",
                "Select one supported local file up to 1 MiB.");
        }

        antiforgeryToken ??= await GetAntiforgeryTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/imports/local");
        request.Headers.Add(OpenLoopsApi.AntiforgeryHeader, antiforgeryToken);
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(content.ToArray());
        file.Headers.ContentType = new(contentType);
        form.Add(file, "file", Path.GetFileName(fileName));
        request.Content = form;

        using var response = await SendAuthenticatedAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            antiforgeryToken = null;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<LocalImportResponse>(
                cancellationToken: cancellationToken)
            ?? throw new OpenLoopsApiException(
                "invalid-response",
                "The local import response was empty.");
    }

    public Task<ProposalOutcomeDto> ConfirmAsync(
        Guid proposalId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        SendAsync<ProposalOutcomeDto>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/proposals/{proposalId:D}/confirm",
            new ConfirmProposalRequest
            {
                ExpectedVersion = expectedVersion,
                IdempotencyKey = idempotencyKey,
            },
            cancellationToken);

    public Task<TaskMutationOutcomeDto> CompleteAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/tasks/{taskId:D}/complete",
            new CompleteTaskRequest
            {
                ExpectedVersion = expectedVersion,
                IdempotencyKey = idempotencyKey,
            },
            cancellationToken);

    public Task<TaskMutationOutcomeDto> CreateManualAsync(
        ManualTaskRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/tasks/manual",
            request,
            cancellationToken);

    public Task<TaskMutationOutcomeDto> UpdateAsync(
        Guid taskId,
        UpdateTaskRequest request,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Put,
            $"{OpenLoopsApi.RoutePrefix}/tasks/{taskId:D}",
            request,
            cancellationToken);

    public Task<TaskMutationOutcomeDto> ReopenAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/tasks/{taskId:D}/reopen",
            new CompleteTaskRequest
            {
                ExpectedVersion = expectedVersion,
                IdempotencyKey = idempotencyKey,
            },
            cancellationToken);

    public Task<TaskMutationOutcomeDto> WaitAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Post,
            $"{OpenLoopsApi.RoutePrefix}/tasks/{taskId:D}/wait",
            new CompleteTaskRequest
            {
                ExpectedVersion = expectedVersion,
                IdempotencyKey = idempotencyKey,
            },
            cancellationToken);

    public Task<TaskMutationOutcomeDto> DeleteAsync(
        Guid taskId,
        long expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        SendAsync<TaskMutationOutcomeDto>(
            HttpMethod.Delete,
            $"{OpenLoopsApi.RoutePrefix}/tasks/{taskId:D}?version={expectedVersion}&idempotencyKey={Uri.EscapeDataString(idempotencyKey)}",
            content: null,
            cancellationToken);

    public async Task<TaskExportDto> ExportAsync(
        CancellationToken cancellationToken = default) =>
        await GetAsync<TaskExportDto>(
            $"{OpenLoopsApi.RoutePrefix}/export",
            cancellationToken)
        ?? throw new OpenLoopsApiException("invalid-response", "The export response was empty.");

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string route,
        object? content,
        CancellationToken cancellationToken)
    {
        antiforgeryToken ??= await GetAntiforgeryTokenAsync(cancellationToken);
        using var request = new HttpRequestMessage(method, route);
        request.Headers.Add(OpenLoopsApi.AntiforgeryHeader, antiforgeryToken);
        if (content is not null)
        {
            request.Content = JsonContent.Create(content);
        }

        using var response = await SendAuthenticatedAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            antiforgeryToken = null;
        }

        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
            ?? throw new OpenLoopsApiException("invalid-response", "The response was empty.");
    }

    private async Task<T?> GetAsync<T>(
        string route,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, route);
        using var response = await SendAuthenticatedAsync(
            request,
            HttpCompletionOption.ResponseContentRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<T>(
            cancellationToken: cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAuthenticatedAsync(
        HttpRequestMessage request,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var authenticationState =
            await authenticationStateProvider.GetAuthenticationStateAsync();
        if (authenticationState.User.Identity?.IsAuthenticated != true)
        {
            throw new OpenLoopsApiException(
                "authentication-required",
                "Sign in again to continue.");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue(
            CircuitDelegation.AuthorizationScheme,
            tokenService.Issue(
                authenticationState.User,
                CircuitDelegation.OpenLoopsAudience));
        if (!string.IsNullOrWhiteSpace(antiforgeryCookie))
        {
            request.Headers.TryAddWithoutValidation("Cookie", antiforgeryCookie);
        }

        var response = await httpClient.SendAsync(
            request,
            completionOption,
            cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            var cookie = values
                .Select(value => value.Split(';', 2)[0])
                .LastOrDefault(value =>
                    value.StartsWith(".AspNetCore.Antiforgery.", StringComparison.Ordinal));
            if (cookie is not null)
            {
                antiforgeryCookie = cookie;
            }
        }

        return response;
    }

    private static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ApiErrorDto? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ApiErrorDto>(
                cancellationToken: cancellationToken);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new OpenLoopsApiException(
                $"http-{(int)response.StatusCode}",
                "The request could not be completed.");
        }

        throw new OpenLoopsApiException(
            error?.Code ?? $"http-{(int)response.StatusCode}",
            error?.Message ?? "The request could not be completed.");
    }

    private async Task<string> GetAntiforgeryTokenAsync(CancellationToken cancellationToken)
    {
        var response = await GetAsync<AntiforgeryTokenDto>(
            OpenLoopsApi.AntiforgeryRoute,
            cancellationToken);
        return response?.Token
            ?? throw new OpenLoopsApiException(
                "antiforgery-unavailable",
                "A request verification token could not be created.");
    }

    private void HandleAuthenticationStateChanged(
        Task<AuthenticationState> authenticationState)
    {
        _ = authenticationState;
        antiforgeryToken = null;
        antiforgeryCookie = null;
    }
}
