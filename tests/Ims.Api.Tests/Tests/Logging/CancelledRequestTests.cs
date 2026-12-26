using System.Net;
using Ims.Api.Tests.Clients;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Application.Features.Auth;
using Ims.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;

namespace Ims.Api.Tests.Tests.Logging;

/// <summary>
/// A person who leaves a page cancels its requests, and SqlClient reports a cancelled command as a SqlException ("A severe error occurred on the current command"), not as an
/// OperationCanceledException. That is no server error: it must not fill the error log, where it would hide the real ones. The other half matters as much: a real failure stays an
/// error in the log, also when the caller has already left.
/// </summary>
[Collection(ApiCollection.Name)]
public class CancelledRequestTests(ApiFixture fixture)
{
    private const string Path = "/api/categories";
    private const string Table = "FROM [Category]";

    [Fact]
    public async Task Given_a_running_query_when_the_caller_leaves_then_the_request_ends_as_499_and_no_error_is_logged()
    {
        var slow = new SlowQuery(Table);
        var log = new LogEvents();
        await using var host = Host(slow, log);
        var client = await SignInAsync(host);

        await LeaveDuringAsync(client, slow);

        Assert.Equal(499, await log.StatusOfAsync(Path));
        Assert.Empty(log.Errors);
    }

    [Fact]
    public async Task Given_a_real_failure_when_the_caller_has_left_then_it_is_still_logged_as_an_error()
    {
        var bug = new InvalidOperationException("a defect in the query");
        var slow = new SlowQuery(Table) { Bug = bug };
        var log = new LogEvents();
        await using var host = Host(slow, log);
        var client = await SignInAsync(host);

        await LeaveDuringAsync(client, slow);

        Assert.Equal(500, await log.StatusOfAsync(Path));
        Assert.Contains(log.Errors, e => ReferenceEquals(e.Exception, bug));
    }

    [Fact]
    public async Task Given_a_running_query_when_the_request_timeout_fires_then_the_answer_is_the_504_and_no_error_is_a_crash()
    {
        var slow = new SlowQuery(Table);
        var log = new LogEvents();
        await using var host = Host(slow, log, TimeSpan.FromSeconds(3));
        var client = await SignInAsync(host);

        var answer = await client.GetAsync(Path);

        answer.ShouldBeProblem(HttpStatusCode.GatewayTimeout);
        Assert.DoesNotContain(log.Errors, e => e.Exception is not null);
    }

    private WebApplicationFactory<Program> Host(SlowQuery slow, LogEvents log, TimeSpan? timeout = null) => fixture.CreateHost(b => b.ConfigureServices(services =>
    {
        services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(slow));
        services.AddSingleton<ILogEventSink>(log);
        if (timeout is { } limit)
            services.PostConfigure<RequestTimeoutOptions>(o => o.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = limit,
                TimeoutStatusCode = o.DefaultPolicy!.TimeoutStatusCode,
                WriteTimeoutResponse = o.DefaultPolicy.WriteTimeoutResponse
            });
    }));

    private async Task<ApiClient> SignInAsync(WebApplicationFactory<Program> host)
    {
        var client = ApiFixture.CreateClient(host);
        client.AccessToken = (await client.Auth.LoginAsync("admin", fixture.Settings.AdminPassword)).Data<AuthResult>().AccessToken;
        return client;
    }

    private static async Task LeaveDuringAsync(ApiClient client, SlowQuery slow)
    {
        using var leave = new CancellationTokenSource();
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new("Bearer", client.AccessToken);
        var answer = client.Http.SendAsync(request, leave.Token);
        await slow.Started.WaitAsync(TimeSpan.FromSeconds(15));
        await Task.Delay(300); // the command is on its way to the server
        await leave.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => answer);
    }
}
