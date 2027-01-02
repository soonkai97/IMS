using System.Net;
using Ims.Api.Tests.Clients;
using Ims.Api.Tests.Harness;
using Ims.Api.Tests.Support;
using Ims.Application;
using Ims.Application.Features.Auth;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Core;

namespace Ims.Api.Tests.Tests.Logging;

/// <summary>
/// The web client asks for a file with the file's own type in Accept and nothing else. When such a request is refused the answer is still the problem with its sentence
/// (the client shows it), and the refusal is not in the log as a crash.
/// </summary>
[Collection(ApiCollection.Name)]
public class FileRequestProblemTests(ApiFixture fixture)
{
    private const string AnyFile = "application/octet-stream";

    [Theory]
    [InlineData("/api/import/templates/no-such-template", ContentTypes.Xlsx, HttpStatusCode.BadRequest)]
    [InlineData("/api/attachments/00000000-0000-4000-8000-00000000dead", AnyFile, HttpStatusCode.NotFound)]
    public async Task Given_a_caller_that_accepts_only_the_file_when_the_request_is_refused_then_the_problem_is_sent_and_no_error_is_logged(string path, string accept, HttpStatusCode status)
    {
        var log = new LogEvents();
        await using var host = fixture.CreateHost(b => b.ConfigureServices(services => services.AddSingleton<ILogEventSink>(log)));
        var client = ApiFixture.CreateClient(host);
        var session = (await client.Auth.LoginAsync("admin", fixture.Settings.AdminPassword)).Data<AuthResult>();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new("Bearer", session.AccessToken);
        request.Headers.Accept.ParseAdd(accept);

        using var answer = await client.Http.SendAsync(request);

        var body = await answer.Content.ReadAsStringAsync();
        Assert.Equal(status, answer.StatusCode);
        Assert.Equal(ProblemResponses.ProblemJson, answer.Content.Headers.ContentType?.MediaType);
        using var problem = System.Text.Json.JsonDocument.Parse(body);
        Assert.True(problem.RootElement.TryGetProperty("detail", out var detail) && !string.IsNullOrWhiteSpace(detail.GetString()), $"No sentence for the person in: {body}");
        Assert.True(problem.RootElement.TryGetProperty("correlationId", out _), $"No correlationId in: {body}");
        Assert.Equal((int)status, await log.StatusOfAsync(path));
        Assert.Empty(log.Errors);
    }
}
