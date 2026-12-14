using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using AnimalDatabase.Api.Services;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Tests;

public class IucnRedListClientTests
{
    private const string TestToken = "test-iucn-token-not-real";

    [Fact]
    public async Task Taxon_by_sis_id_uses_v4_path_and_parses_documented_fields()
    {
        var handler = new QueuedIucnHandler(JsonResponse(Fixture("sis-lion-shaped.json")));
        var client = CreateClient(handler);

        var result = await client.Client.GetTaxonBySisIdAsync(15951);

        Assert.Equal(IucnApiOutcome.Found, result.Outcome);
        Assert.Equal(15951, result.Value!.SisId);
        Assert.Equal("Panthera leo", result.Value.ScientificName);
        Assert.Equal("ANIMALIA", result.Value.KingdomName);
        Assert.Equal(3, result.Value.Assessments.Count);
        Assert.Equal("1", result.Value.Assessments[0].ScopeCodes[0]);
        Assert.Equal("/api/v4/taxa/sis/15951", handler.Requests.Single().Uri!.AbsolutePath);
        Assert.Equal(TestToken, handler.Requests.Single().Authorization);
        Assert.True(handler.Requests.Single().AcceptsJson);
    }

    [Fact]
    public async Task Assessment_year_is_parsed_when_the_api_returns_a_number()
    {
        var response = JsonResponse("""
            {"taxon":{"sis_id":123,"scientific_name":"Panthera leo","kingdom_name":"ANIMALIA"},
             "assessments":[{"assessment_id":9,"year_published":2024,"latest":true,
              "red_list_category_code":"LC","scopes":[{"code":1}]}]}
            """);
        var handler = new QueuedIucnHandler(response);
        var client = CreateClient(handler);

        var result = await client.Client.GetTaxonBySisIdAsync(123);

        Assert.Equal(IucnApiOutcome.Found, result.Outcome);
        Assert.Equal("2024", result.Value!.Assessments.Single().YearPublished);
    }

    [Fact]
    public async Task Assessment_range_lookup_uses_the_v4_assessment_path_and_parses_locations_and_faos()
    {
        var response = JsonResponse("""
            {
              "assessment_id": 510003,
              "year_published": 2021,
              "url": "https://www.iucnredlist.org/species/15951/510003",
              "locations": [{
                "is_endemic": true,
                "origin": "Native",
                "presence": "Extant",
                "code": "NG",
                "description": {"en": "Nigeria"}
              }],
              "faos": [{"code": "21", "description": {"en": "Atlantic, Northwest"}}]
            }
            """);
        var handler = new QueuedIucnHandler(response);
        var client = CreateClient(handler);

        var result = await client.Client.GetAssessmentAsync(510003);

        Assert.Equal(IucnApiOutcome.Found, result.Outcome);
        Assert.Equal(510003, result.Value!.AssessmentId);
        Assert.Equal(2021, result.Value.YearPublished);
        Assert.Equal("https://www.iucnredlist.org/species/15951/510003", result.Value.Url);
        var location = Assert.Single(result.Value.Locations);
        Assert.True(location.IsEndemic);
        Assert.Equal("Native", location.Origin);
        Assert.Equal("Extant", location.Presence);
        Assert.Equal("NG", location.Code);
        Assert.Equal("Nigeria", location.Description);
        var fao = Assert.Single(result.Value.Faos);
        Assert.Equal("21", fao.Code);
        Assert.Equal("Atlantic, Northwest", fao.Description);
        Assert.Equal("/api/v4/assessment/510003", handler.Requests.Single().Uri!.AbsolutePath);
        Assert.Equal(TestToken, handler.Requests.Single().Authorization);
        Assert.True(handler.Requests.Single().AcceptsJson);
    }

    [Fact]
    public async Task Assessment_range_parser_keeps_missing_or_oddly_typed_fields_null()
    {
        var handler = new QueuedIucnHandler(JsonResponse("""
            {
              "assessment_id": "not-an-id",
              "year_published": {},
              "url": false,
              "locations": [{
                "is_endemic": "true",
                "origin": 1,
                "presence": false,
                "code": 9,
                "description": {"en": true}
              }],
              "faos": [{"code": 21, "description": {"en": 1}}]
            }
            """));
        var client = CreateClient(handler);

        var result = await client.Client.GetAssessmentAsync(99);

        Assert.Equal(IucnApiOutcome.Found, result.Outcome);
        Assert.Null(result.Value!.AssessmentId);
        Assert.Null(result.Value.YearPublished);
        Assert.Null(result.Value.Url);
        var location = Assert.Single(result.Value.Locations);
        Assert.Null(location.IsEndemic);
        Assert.Null(location.Origin);
        Assert.Null(location.Presence);
        Assert.Null(location.Code);
        Assert.Null(location.Description);
        var fao = Assert.Single(result.Value.Faos);
        Assert.Null(fao.Code);
        Assert.Null(fao.Description);
    }

    [Fact]
    public async Task Malformed_assessment_body_is_unavailable()
    {
        var handler = new QueuedIucnHandler(JsonResponse("{ malformed json"));
        var client = CreateClient(handler);

        var result = await client.Client.GetAssessmentAsync(99);

        Assert.Equal(IucnApiOutcome.Unavailable, result.Outcome);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Scientific_name_lookup_supports_binomials_and_trinomials()
    {
        var handler = new QueuedIucnHandler(
            JsonResponse(Fixture("scientific-name-lion.json")),
            JsonResponse(Fixture("scientific-name-lion.json")));
        var client = CreateClient(handler);

        var binomial = await client.Client.FindTaxonByScientificNameAsync("Panthera leo");
        var trinomial = await client.Client.FindTaxonByScientificNameAsync("Phalacrocorax carbo lucidus");

        Assert.Equal(IucnApiOutcome.Found, binomial.Outcome);
        Assert.Equal("genus_name=Panthera&species_name=leo", handler.Requests[0].Uri!.Query.TrimStart('?'));
        Assert.Equal("genus_name=Phalacrocorax&species_name=carbo&infra_name=lucidus",
            handler.Requests[1].Uri!.Query.TrimStart('?'));
    }

    [Theory]
    [InlineData("oneword")]
    [InlineData("Too many parts here")]
    [InlineData("Panthera sp.")]
    [InlineData("Panthera leo2")]
    [InlineData("Panthera × leo")]
    public async Task Invalid_species_names_are_skipped_without_a_request(string name)
    {
        var handler = new QueuedIucnHandler();
        var client = CreateClient(handler);

        var result = await client.Client.FindTaxonByScientificNameAsync(name);

        Assert.Equal(IucnApiOutcome.NotFound, result.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Bearer_authentication_is_used_only_when_configured()
    {
        var handler = new QueuedIucnHandler(JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler, authScheme: "Bearer");

        await client.Client.GetRedListVersionAsync();

        Assert.Equal($"Bearer {TestToken}", handler.Requests.Single().Authorization);
    }

    [Fact]
    public async Task Empty_token_makes_no_request()
    {
        var handler = new QueuedIucnHandler(JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler, token: " ");

        var result = await client.Client.GetRedListVersionAsync();

        Assert.Equal(IucnApiOutcome.Unavailable, result.Outcome);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, IucnApiOutcome.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, IucnApiOutcome.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, IucnApiOutcome.Unauthorized)]
    public async Task Expected_http_errors_map_to_result_outcomes(HttpStatusCode statusCode,
        IucnApiOutcome expected)
    {
        var handler = new QueuedIucnHandler(new HttpResponseMessage(statusCode));
        var client = CreateClient(handler);

        var result = await client.Client.GetTaxonBySisIdAsync(123);

        Assert.Equal(expected, result.Outcome);
        if (expected == IucnApiOutcome.Unauthorized)
        {
            var repeated = await client.Client.GetTaxonBySisIdAsync(123);
            Assert.Equal(IucnApiOutcome.Unauthorized, repeated.Outcome);
            Assert.Single(handler.Requests);
            Assert.Contains("IUCN rejected the configured token; lookups paused", client.Logger.Messages);
        }
    }

    [Fact]
    public async Task Breaker_blocks_a_caller_already_waiting_at_the_shared_gate()
    {
        var handler = new BlockingIucnHandler();
        var client = CreateClient(handler);

        var firstRequest = client.Client.GetRedListVersionAsync();
        await handler.FirstRequestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queuedRequest = client.Client.GetRedListVersionAsync();
        handler.FirstResponse.SetResult(new HttpResponseMessage(HttpStatusCode.Forbidden));

        var first = await firstRequest;
        var queued = await queuedRequest;

        Assert.Equal(IucnApiOutcome.Unauthorized, first.Outcome);
        Assert.Equal(IucnApiOutcome.Unauthorized, queued.Outcome);
        Assert.Equal(1, handler.RequestCount);
    }

    [Fact]
    public async Task Breaker_stays_open_for_sixty_minutes_then_allows_a_request()
    {
        var handler = new QueuedIucnHandler(new HttpResponseMessage(HttpStatusCode.Unauthorized),
            JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler);

        Assert.Equal(IucnApiOutcome.Unauthorized, (await client.Client.GetRedListVersionAsync()).Outcome);
        client.Clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(IucnApiOutcome.Unauthorized, (await client.Client.GetRedListVersionAsync()).Outcome);
        Assert.Single(handler.Requests);
        client.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(IucnApiOutcome.Found, (await client.Client.GetRedListVersionAsync()).Outcome);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Rate_limit_retries_honour_retry_after_and_cap_it()
    {
        var throttled = new HttpResponseMessage((HttpStatusCode)429);
        throttled.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(10));
        var handler = new QueuedIucnHandler(throttled, JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler);

        var result = await client.Client.GetRedListVersionAsync();

        Assert.Equal(IucnApiOutcome.Found, result.Outcome);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(TimeSpan.FromMinutes(5), Assert.Single(client.Delay.Delays));
    }

    [Fact]
    public async Task Rate_limit_without_retry_after_waits_sixty_seconds()
    {
        var handler = new QueuedIucnHandler(new HttpResponseMessage((HttpStatusCode)429),
            JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler);

        await client.Client.GetRedListVersionAsync();

        Assert.Equal(TimeSpan.FromSeconds(60), Assert.Single(client.Delay.Delays));
    }

    [Fact]
    public async Task Server_errors_and_http_exceptions_retry_once()
    {
        var handler = new QueuedIucnHandler(
            new HttpResponseMessage(HttpStatusCode.InternalServerError),
            JsonResponse(Fixture("red-list-version.json")),
            new HttpRequestException(TestToken),
            JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler);

        var serverError = await client.Client.GetRedListVersionAsync();
        var exception = await client.Client.GetRedListVersionAsync();

        Assert.Equal(IucnApiOutcome.Found, serverError.Outcome);
        Assert.Equal(IucnApiOutcome.Found, exception.Outcome);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)], client.Delay.Delays);
        Assert.DoesNotContain(TestToken, string.Join(" ", client.Logger.Messages));
    }

    [Fact]
    public async Task Timeouts_retry_once_and_user_cancellation_propagates()
    {
        var handler = new QueuedIucnHandler(new TaskCanceledException("timeout"),
            new TaskCanceledException("timeout"));
        var client = CreateClient(handler);

        var timedOut = await client.Client.GetRedListVersionAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelledHandler = new QueuedIucnHandler();
        var cancelled = CreateClient(cancelledHandler);

        Assert.Equal(IucnApiOutcome.Unavailable, timedOut.Outcome);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelled.Client.GetRedListVersionAsync(cancellation.Token));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Empty(cancelledHandler.Requests);
    }

    [Fact]
    public async Task Invalid_json_and_repeated_server_errors_are_unavailable()
    {
        var handler = new QueuedIucnHandler(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not-json") },
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var client = CreateClient(handler);

        var malformed = await client.Client.GetRedListVersionAsync();
        var unavailable = await client.Client.GetRedListVersionAsync();

        Assert.Equal(IucnApiOutcome.Unavailable, malformed.Outcome);
        Assert.Equal(IucnApiOutcome.Unavailable, unavailable.Outcome);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Shared_gate_enforces_minimum_spacing_between_requests()
    {
        var handler = new QueuedIucnHandler(
            JsonResponse(Fixture("red-list-version.json")),
            JsonResponse(Fixture("red-list-version.json")));
        var client = CreateClient(handler, delayMs: 1500);

        await client.Client.GetRedListVersionAsync();
        await client.Client.GetRedListVersionAsync();

        Assert.Equal(TimeSpan.FromMilliseconds(1500), Assert.Single(client.Delay.Delays));
    }

    [Fact]
    public async Task Client_outcomes_and_logs_never_include_the_configured_token()
    {
        var success = CreateClient(new QueuedIucnHandler(JsonResponse(Fixture("red-list-version.json"))));
        var unauthorized = CreateClient(new QueuedIucnHandler(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var rateLimited = CreateClient(new QueuedIucnHandler(
            new HttpResponseMessage((HttpStatusCode)429), new HttpResponseMessage((HttpStatusCode)429)));
        var unavailable = CreateClient(new QueuedIucnHandler(
            new HttpResponseMessage(HttpStatusCode.InternalServerError),
            new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var exception = CreateClient(new QueuedIucnHandler(new HttpRequestException(TestToken),
            new HttpRequestException(TestToken)));
        var scenarios = new[]
        {
            (Client: success, Expected: IucnApiOutcome.Found),
            (Client: unauthorized, Expected: IucnApiOutcome.Unauthorized),
            (Client: rateLimited, Expected: IucnApiOutcome.RateLimited),
            (Client: unavailable, Expected: IucnApiOutcome.Unavailable),
            (Client: exception, Expected: IucnApiOutcome.Unavailable)
        };

        foreach (var scenario in scenarios)
        {
            var result = await scenario.Client.Client.GetRedListVersionAsync();
            Assert.Equal(scenario.Expected, result.Outcome);
            Assert.DoesNotContain(TestToken, string.Join(" ", scenario.Client.Logger.Messages));
            Assert.DoesNotContain(scenario.Client.Logger.Exceptions,
                error => error?.Message.Contains(TestToken) == true);
            Assert.DoesNotContain(TestToken, JsonSerializer.Serialize(result));
        }
    }

    private static (IucnRedListClient Client, TestIucnDelay Delay, TestIucnLogger<IucnUnauthorizedBreaker> Logger,
        TestIucnClock Clock)
        CreateClient(HttpMessageHandler handler, string? token = TestToken, string authScheme = "", int delayMs = 0)
    {
        var settings = new IucnSettings
        {
            ApiToken = token ?? string.Empty,
            AuthScheme = authScheme,
            BaseUrl = "https://api.iucnredlist.org/",
            DelayBetweenRequestsMs = delayMs
        };
        var clock = new TestIucnClock();
        var delay = new TestIucnDelay(clock);
        var logger = new TestIucnLogger<IucnUnauthorizedBreaker>();
        var breaker = new IucnUnauthorizedBreaker(logger, clock);
        var requestGate = new IucnRequestGate(Options.Create(settings), delay, clock);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri(settings.BaseUrl) };
        return (new IucnRedListClient(httpClient, Options.Create(settings), requestGate, breaker, delay, clock), delay,
            logger, clock);
    }

    private static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "iucn", name));

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json)
    };

    private sealed class QueuedIucnHandler(params object[] responses) : HttpMessageHandler
    {
        private readonly Queue<object> _responses = new(responses);

        public List<RequestSnapshot> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(new RequestSnapshot(request.RequestUri, request.Headers.Authorization?.ToString(),
                request.Headers.Accept.Contains(new MediaTypeWithQualityHeaderValue("application/json"))));
            var response = _responses.Dequeue();
            if (response is Exception exception)
            {
                throw exception;
            }

            return Task.FromResult((HttpResponseMessage)response);
        }
    }

    private sealed class BlockingIucnHandler : HttpMessageHandler
    {
        public TaskCompletionSource FirstRequestStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpResponseMessage> FirstResponse { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RequestCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            if (RequestCount == 1)
            {
                FirstRequestStarted.TrySetResult();
                return await FirstResponse.Task;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"red_list_version\":\"2026-2\"}")
            };
        }
    }

    private sealed record RequestSnapshot(Uri? Uri, string? Authorization, bool AcceptsJson);
}