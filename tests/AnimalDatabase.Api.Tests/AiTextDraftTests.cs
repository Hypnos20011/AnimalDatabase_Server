using System.Net;
using System.Text;
using System.Text.Json;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

public class AiTextDraftTests
{
    private const string FakeKey = "sk-ant-test-anthropic-key-not-real";
    private const string ApiKeyHeaderName = "x-" + "api-key";
    private const string ValidAnswer = "{\"noGoodSources\":false,\"profile\":\"The okapi lives in forests. It browses leaves. Its stripes are distinctive.\",\"funFact\":\"Its stripes help calves follow their mothers. The pattern is unique.\",\"commonName\":\"Okapi\",\"scientificName\":\"Okapia johnstoni\"}";
    private static readonly string[] ConfiguredBlockedDomains =
    [
        "wikipedia.org", "wikimedia.org", "wikispecies.org", "wikidata.org", "wikiwand.com", "dbpedia.org",
        "fandom.com", "everybodywiki.com"
    ];

    [Fact]
    public void Blocked_domains_default_to_empty()
    {
        Assert.Empty(new AnthropicSettings().BlockedDomains);
    }

    [Fact]
    public async Task Request_uses_configured_anthropic_messages_shape_and_keeps_animal_data_in_user_message()
    {
        var settings = new AnthropicSettings { ApiKey = FakeKey, BlockedDomains = ConfiguredBlockedDomains };
        var (service, handler, _) = CreateService(settings,
            JsonReply(ValidAnswer, new CitationFixture("Study", "https://example.org/study")));

        var result = await service.DraftAsync(new AiTextDraftRequest
        {
            Name = "Okapi typed by editor",
            CommonName = "Common okapi",
            ScientificName = "Okapia johnstoni",
            TaxonomicClass = "Mammalia"
        });

        var captured = Assert.Single(handler.Requests);
        using var request = JsonDocument.Parse(captured.Body);
        var root = request.RootElement;
        var tool = Assert.Single(root.GetProperty("tools").EnumerateArray());
        var messages = root.GetProperty("messages");
        var userMessage = Assert.Single(messages.EnumerateArray());
        var userText = userMessage.GetProperty("content").GetString();

        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.Equal("/v1/messages", captured.Uri.AbsolutePath);
        Assert.Equal(FakeKey, captured.ApiKey);
        Assert.Equal("2026-10-21", captured.ApiVersion);
        Assert.Equal("claude-sonnet-5-5", root.GetProperty("model").GetString());
        Assert.Equal(4096, root.GetProperty("max_tokens").GetInt32());
        Assert.Equal("medium", root.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.False(root.GetProperty("output_config").TryGetProperty("format", out _));
        Assert.False(root.TryGetProperty("stream", out _));
        Assert.Equal("web_search_20250305", tool.GetProperty("type").GetString());
        Assert.Equal("web_search", tool.GetProperty("name").GetString());
        Assert.Equal(5, tool.GetProperty("max_uses").GetInt32());
        Assert.False(tool.TryGetProperty("allowed_domains", out _));
        Assert.Contains("wikipedia.org", tool.GetProperty("blocked_domains").EnumerateArray()
            .Select(domain => domain.GetString()));
        Assert.Contains("wikimedia.org", tool.GetProperty("blocked_domains").EnumerateArray()
            .Select(domain => domain.GetString()));
        Assert.Contains("wikiwand.com", tool.GetProperty("blocked_domains").EnumerateArray()
            .Select(domain => domain.GetString()));
        Assert.Equal(AiTextDraftPrompt.System, root.GetProperty("system").GetString());
        Assert.Contains("Okapi typed by editor", userText);
        Assert.Contains("Common okapi", userText);
        Assert.Contains("Okapia johnstoni", userText);
        Assert.Contains("Mammalia", userText);
        Assert.DoesNotContain("Okapi typed by editor", root.GetProperty("system").GetString());
        Assert.False(captured.Headers.ContainsKey("Authorization"));
        Assert.Equal("application/json", captured.ContentType);
        Assert.False(result.NoGoodSources);
    }

    [Fact]
    public void Prompt_requires_name_free_nonvisual_text_and_unique_content_words()
    {
        Assert.Contains("profile: exactly 3 sentences", AiTextDraftPrompt.System);
        Assert.Contains("funFact: exactly 2 sentences", AiTextDraftPrompt.System);
        Assert.Contains("Never use any word from the animal's common or scientific name in either text",
            AiTextDraftPrompt.System);
        Assert.Contains("profile must not describe appearance, location or range, habitat, conservation status or threats",
            AiTextDraftPrompt.System);
        Assert.Contains("funFact must not be about diet or physical description", AiTextDraftPrompt.System);
        Assert.Contains("No content word may appear twice in the same sentence", AiTextDraftPrompt.System);
        Assert.Contains("Do not ask for or return habitat text or habitat type chips", AiTextDraftPrompt.System);
        Assert.Contains("dangerLevel only as Harmless, Mild, Venomous or Dangerous", AiTextDraftPrompt.System);
        Assert.Contains("activityPattern only as Diurnal, Nocturnal, Crepuscular or Cathemeral", AiTextDraftPrompt.System);
        Assert.Contains("skittishness only as Low, Medium or High", AiTextDraftPrompt.System);
        Assert.Contains("Mild means a painful bite, sting or kick that is not dangerous to people",
            AiTextDraftPrompt.System);
        Assert.Contains("how quickly the animal flees from people", AiTextDraftPrompt.System);
        Assert.Contains("Answer false unless the animal is clearly harmless and commonly handled",
            AiTextDraftPrompt.System);
        Assert.Contains("\"handlingOk\": null", AiTextDraftPrompt.System);
        Assert.DoesNotContain("\"habitat\":", AiTextDraftPrompt.System);
        Assert.DoesNotContain("\"habitatTypes\":", AiTextDraftPrompt.System);
    }

    [Fact]
    public async Task Valid_game_fact_suggestions_are_returned()
    {
        var answer = JsonSerializer.Serialize(new
        {
            noGoodSources = false,
            profile = "The okapi lives in forests. It browses leaves. Its stripes are distinctive.",
            funFact = "Its stripes help calves follow their mothers. The pattern is unique.",
            dangerLevel = "Dangerous",
            activityPattern = "Cathemeral",
            skittishness = "Medium",
            handlingOk = false
        });
        var (service, _, _) = CreateService(JsonReply(answer,
            new CitationFixture("Source", "https://example.org")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal("Dangerous", result.DangerLevel);
        Assert.Equal("Cathemeral", result.ActivityPattern);
        Assert.Equal("Medium", result.Skittishness);
        Assert.False(result.HandlingOk);
    }

    [Fact]
    public async Task Invalid_game_fact_suggestions_are_ignored_without_rejecting_text()
    {
        var answer = JsonSerializer.Serialize(new
        {
            noGoodSources = false,
            profile = "The okapi lives in forests. It browses leaves. Its stripes are distinctive.",
            funFact = "Its stripes help calves follow their mothers. The pattern is unique.",
            dangerLevel = "dangerous",
            activityPattern = "Night",
            skittishness = 3,
            handlingOk = "false"
        });
        var (service, _, _) = CreateService(JsonReply(answer,
            new CitationFixture("Source", "https://example.org")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        Assert.NotNull(result.Profile);
        Assert.Null(result.DangerLevel);
        Assert.Null(result.ActivityPattern);
        Assert.Null(result.Skittishness);
        Assert.Null(result.HandlingOk);
    }

    [Fact]
    public async Task Rule_violations_return_the_draft_with_warnings_without_retrying()
    {
        const string profile = "The okapi watches quietly. The animal cares for young. It learns quickly.";
        const string funFact = "A remarkable remarkable event happens. Another animal follows.";
        var answer = JsonSerializer.Serialize(new
        {
            noGoodSources = false,
            profile,
            funFact,
            commonName = "Okapi",
            scientificName = "Okapia johnstoni"
        });
        var (service, handler, _) = CreateService(JsonReply(answer,
            new CitationFixture("Source", "https://example.org")));

        var result = await service.DraftAsync(new AiTextDraftRequest
        {
            Name = "Okapi",
            CommonName = "Okapi",
            ScientificName = "Okapia johnstoni"
        });

        Assert.Equal(profile, result.Profile);
        Assert.Equal(funFact, result.FunFact);
        Assert.Contains("The profile uses a name word: okapi.", result.Warnings);
        Assert.Contains("Did you know repeats a content word: remarkable.", result.Warnings);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Request_deduplicates_blocked_domains_case_insensitively()
    {
        var settings = new AnthropicSettings
        {
            ApiKey = FakeKey,
            BlockedDomains = ["wikipedia.org", "WIKIPEDIA.ORG", "wikimedia.org"]
        };
        var (service, handler, _) = CreateService(settings,
            JsonReply(ValidAnswer, new CitationFixture("Study", "https://example.org/study")));

        await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        using var request = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var domains = request.RootElement.GetProperty("tools")[0].GetProperty("blocked_domains")
            .EnumerateArray().Select(domain => domain.GetString()).ToArray();
        Assert.Equal(new[] { "wikipedia.org", "wikimedia.org" }, domains);
    }

    [Fact]
    public async Task Model_and_web_search_tool_type_can_be_changed_by_settings()
    {
        var settings = new AnthropicSettings
        {
            ApiKey = FakeKey,
            Model = "configured-model",
            WebSearchToolType = "web_search_20260209"
        };
        var (service, handler, _) = CreateService(settings, JsonReply(ValidAnswer,
            new CitationFixture("Study", "https://example.org/study")));

        await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        using var request = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal("configured-model", request.RootElement.GetProperty("model").GetString());
        Assert.Equal("web_search_20260209", request.RootElement.GetProperty("tools")[0].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Parses_fenced_json_with_surrounding_text_and_missing_optional_names()
    {
        const string answer = "Research complete. ```json\n{\"noGoodSources\":false,\"profile\":\"Three sentences. Here is two. Here is three.\",\"funFact\":\"One fact. Another sentence.\"}\n``` Done.";
        var (service, _, _) = CreateService(JsonReply(answer, new CitationFixture("Source", "https://example.org")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal("Three sentences. Here is two. Here is three.", result.Profile);
        Assert.Null(result.CommonName);
        Assert.Null(result.ScientificName);
        Assert.Null(result.DangerLevel);
        Assert.Null(result.ActivityPattern);
        Assert.Null(result.Skittishness);
        Assert.Null(result.HandlingOk);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Concatenates_text_blocks_and_cleans_markdown_citations_and_fun_fact_labels()
    {
        const string firstPart = "Context: {\"noGoodSources\":false,\"profile\":\"**The lion** [1] lives in Africa.\\nIt is striped. It roars.\",\"funFact\":\"`Fun fact: **Its** stripes are unique. It sleeps at night.\",\"scientificName\":\" P. leo \"";
        const string secondPart = ",\"commonName\":null} end.";
        var response = JsonSerializer.Serialize(new
        {
            content = new object[]
            {
                TextBlock(firstPart, new CitationFixture("First title", "HTTPS://Science.Example/Study/?utm_source=test#one"),
                    new CitationFixture("", "https://museum.example/info"),
                    new CitationFixture("Blocked", "https://wikipedia.org/wiki/Lion"),
                    new CitationFixture("Blocked subdomain", "https://en.wikipedia.org/wiki/Lion"),
                    new CitationFixture("Bad scheme", "javascript:alert(1)"),
                    new CitationFixture("Relative", "/relative")),
                TextBlock(secondPart, new CitationFixture("Duplicate", "https://science.example/Study#two"))
            },
            stop_reason = "end_turn",
            usage = new { input_tokens = 13, output_tokens = 21, server_tool_use = new { web_search_requests = 2 } }
        });
        var settings = new AnthropicSettings { ApiKey = FakeKey, BlockedDomains = ConfiguredBlockedDomains };
        var (service, _, _) = CreateService(settings, response);

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "lion" });

        Assert.Equal("The lion lives in Africa. It is striped. It roars.", result.Profile);
        Assert.Equal("Its stripes are unique. It sleeps at night.", result.FunFact);
        Assert.Equal("P. leo", result.ScientificName);
        Assert.Collection(result.Sources,
            source =>
            {
                Assert.Equal("First title", source.Title);
                Assert.Equal("https://science.example/Study", source.Url);
            },
            source =>
            {
                Assert.Equal("museum.example", source.Title);
                Assert.Equal("https://museum.example/info", source.Url);
            });
    }

    [Fact]
    public async Task Sources_are_deduplicated_capped_at_eight_and_titles_are_limited()
    {
        var citations = Enumerable.Range(0, 10)
            .Select(index => new CitationFixture(new string('t', 220), $"https://research.example/paper-{index}"))
            .ToArray();
        var (service, _, _) = CreateService(JsonReply(ValidAnswer, citations));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal(8, result.Sources.Count);
        Assert.All(result.Sources, source => Assert.Equal(200, source.Title.Length));
        Assert.Equal("https://research.example/paper-0", result.Sources[0].Url);
        Assert.Equal("https://research.example/paper-7", result.Sources[7].Url);
    }

    [Fact]
    public async Task Model_selected_search_results_are_returned_without_text_citations()
    {
        var answer = AnswerWithSources("https://research.example/okapi?utm_source=search#facts");
        var (service, _, logger) = CreateService(JsonReplyWithSearchResults(answer,
            [new SearchResultFixture("Okapi study", "https://research.example/okapi")]));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        var source = Assert.Single(result.Sources);
        Assert.Equal("Okapi study", source.Title);
        Assert.Equal("https://research.example/okapi", source.Url);
        Assert.Contains(logger.Messages, message => message.Contains(
            "citations=0, search_results=1, model_source_urls=1, model_source_urls_kept=1", StringComparison.Ordinal));
        Assert.DoesNotContain("https://research.example/okapi", string.Join(" ", logger.Messages));
        Assert.DoesNotContain("Okapi study", string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task Unmatched_model_source_urls_are_dropped_and_reason_is_logged()
    {
        var answer = AnswerWithSources("https://hallucinated.example/okapi");
        var (service, _, logger) = CreateService(JsonReplyWithSearchResults(answer,
            [new SearchResultFixture("Other result", "https://research.example/okapi")]));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.True(result.NoGoodSources);
        Assert.Empty(result.Sources);
        Assert.Equal("Couldn't find good scientific sources for this animal, so no draft was written.", result.Message);
        Assert.Contains(logger.Messages, message => message.Contains("noSourcesReason=no-usable-sources", StringComparison.Ordinal) &&
            message.Contains("model_source_urls=1, model_source_urls_kept=0", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Blocked_search_result_host_is_never_returned_when_selected_by_model()
    {
        var settings = new AnthropicSettings { ApiKey = FakeKey, BlockedDomains = ConfiguredBlockedDomains };
        var answer = AnswerWithSources("https://en.wikipedia.org/wiki/Okapi", "https://research.example/okapi");
        var (service, _, _) = CreateService(settings, JsonReplyWithSearchResults(answer,
        [
            new SearchResultFixture("Blocked result", "https://en.wikipedia.org/wiki/Okapi"),
            new SearchResultFixture("Usable result", "https://research.example/okapi")
        ]));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        Assert.Equal("Usable result", Assert.Single(result.Sources).Title);
        Assert.DoesNotContain(result.Sources, source => source.Url.Contains("wikipedia.org", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Citations_precede_model_sources_without_duplicates_and_combined_sources_are_capped()
    {
        var citations = Enumerable.Range(0, 7)
            .Select(index => new CitationFixture($"Citation {index}", $"https://research.example/citation-{index}"))
            .ToArray();
        var sourceUrls = new[]
        {
            "https://research.example/citation-0?utm_source=search#section",
            "https://research.example/model-1",
            "https://research.example/model-2"
        };
        var searchResults = new[]
        {
            new SearchResultFixture("Duplicate citation result", "https://research.example/citation-0"),
            new SearchResultFixture("Model result 1", "https://research.example/model-1"),
            new SearchResultFixture("Model result 2", "https://research.example/model-2")
        };
        var (service, _, logger) = CreateService(JsonReplyWithSearchResults(AnswerWithSources(sourceUrls),
            searchResults, citations));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal(8, result.Sources.Count);
        for (var index = 0; index < 7; index++)
        {
            Assert.Equal($"Citation {index}", result.Sources[index].Title);
        }
        Assert.Equal("Model result 1", result.Sources[7].Title);
        Assert.Equal("https://research.example/model-1", result.Sources[7].Url);
        Assert.DoesNotContain(result.Sources, source => source.Url == "https://research.example/model-2");
        Assert.Contains(logger.Messages, message => message.Contains(
            "citations=7, search_results=3, model_source_urls=3, model_source_urls_kept=1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_results_collected_before_pause_turn_can_be_selected_after_continuation()
    {
        var pausedResponse = JsonSerializer.Serialize(new
        {
            content = new object[]
            {
                new { type = "server_tool_use", id = "srvtoolu_test", name = "web_search", input = new { query = "okapi" } },
                SearchResultBlock(new SearchResultFixture("Paused search result", "https://research.example/okapi"))
            },
            stop_reason = "pause_turn"
        });
        var finalResponse = JsonTextReply(AnswerWithSources("https://research.example/okapi"));
        var (service, handler, logger) = CreateService(pausedResponse, finalResponse);

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal(2, handler.Requests.Count);
        var source = Assert.Single(result.Sources);
        Assert.Equal("Paused search result", source.Title);
        Assert.Contains(logger.Messages, message => message.Contains("search_results=1", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Missing_or_null_model_source_urls_still_parse(bool useNull)
    {
        var answer = useNull ? AnswerWithNullSources() : ValidAnswer;
        var (service, _, _) = CreateService(JsonReply(answer,
            new CitationFixture("Citation", "https://research.example/okapi")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        Assert.Single(result.Sources);
    }

    [Fact]
    public async Task Non_string_model_source_urls_are_skipped_without_failing_parsing()
    {
        const string answer = "{\"noGoodSources\":false,\"profile\":\"The okapi lives in forests. It browses leaves. Its stripes are distinctive.\",\"funFact\":\"Its stripes help calves follow their mothers. The pattern is unique.\",\"sourceUrls\":[\"https://research.example/okapi\",17,null]}";
        var (service, _, logger) = CreateService(JsonReplyWithSearchResults(answer,
            [new SearchResultFixture("Okapi study", "https://research.example/okapi")]));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        Assert.Equal("Okapi study", Assert.Single(result.Sources).Title);
        Assert.Contains(logger.Messages, message => message.Contains("model_source_urls=1, model_source_urls_kept=1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Zero_citations_produce_the_no_good_sources_answer_even_when_text_is_returned()
    {
        var (service, _, logger) = CreateService(JsonReply(ValidAnswer));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.True(result.NoGoodSources);
        Assert.Null(result.Profile);
        Assert.Null(result.FunFact);
        Assert.Empty(result.Sources);
        Assert.Equal("Couldn't find good scientific sources for this animal, so no draft was written.", result.Message);
        Assert.Contains(logger.Messages, message => message.Contains("noSourcesReason=no-usable-sources", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Model_no_good_sources_answer_is_returned_without_text_or_sources()
    {
        var (service, _, logger) = CreateService(JsonReply("{\"noGoodSources\":true}"));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.True(result.NoGoodSources);
        Assert.Null(result.Profile);
        Assert.Null(result.FunFact);
        Assert.Empty(result.Sources);
        Assert.Equal("Couldn't find good scientific sources for this animal, so no draft was written.", result.Message);
        Assert.Null(result.DangerLevel);
        Assert.Null(result.ActivityPattern);
        Assert.Null(result.Skittishness);
        Assert.Null(result.HandlingOk);
        Assert.Contains(logger.Messages, message => message.Contains("noGoodSources=True", StringComparison.Ordinal) &&
            message.Contains("noSourcesReason=model", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\"noGoodSources\":false,\"profile\":17,\"funFact\":\"A fact. Another sentence.\"}")]
    [InlineData("No JSON in this answer")]
    [InlineData("{\"noGoodSources\":false,\"profile\":\"  ** [1] **  \",\"funFact\":\"A fact. Another sentence.\"}")]
    public async Task Unreadable_model_answers_return_the_friendly_error(string answer)
    {
        var (service, _, logger) = CreateService(JsonReply(answer, new CitationFixture("Source", "https://example.org")));

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal(502, exception.StatusCode);
        Assert.Equal("The AI answer couldn't be read. Try again.", exception.Message);
        Assert.Contains(logger.Messages, message => message.Contains("unreadable_response", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sentence_mismatches_return_the_draft_with_warnings_instead_of_retrying()
    {
        const string answer = "{\"noGoodSources\":false,\"profile\":\"One. Two. Three. Four.\",\"funFact\":\"One sentence.\"}";
        var (service, handler, _) = CreateService(JsonReply(answer, new CitationFixture("Source", "https://example.org")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.Equal("One. Two. Three. Four.", result.Profile);
        Assert.Equal("One sentence.", result.FunFact);
        Assert.Equal(2, result.Warnings.Count);
        Assert.Equal("The profile has 4 sentences instead of 3.", result.Warnings[0]);
        Assert.Equal("The Did you know text has 1 sentence instead of 2.", result.Warnings[1]);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Pause_turn_continues_with_assistant_content_and_sums_usage()
    {
        const string pausedResponse = "{\"content\":[{\"type\":\"server_tool_use\",\"id\":\"srvtoolu_test\",\"name\":\"web_search\",\"input\":{\"query\":\"test animal\"}}],\"stop_reason\":\"pause_turn\",\"usage\":{\"input_tokens\":10,\"output_tokens\":4,\"server_tool_use\":{\"web_search_requests\":1}}}";
        var (service, handler, logger) = CreateService(pausedResponse,
            JsonReply(ValidAnswer, [new CitationFixture("Source", "https://example.org")], inputTokens: 20,
                outputTokens: 6, searches: 2));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" });

        Assert.False(result.NoGoodSources);
        Assert.Equal(2, handler.Requests.Count);
        using var secondRequest = JsonDocument.Parse(handler.Requests[1].Body);
        var secondMessages = secondRequest.RootElement.GetProperty("messages");
        Assert.Equal(2, secondMessages.GetArrayLength());
        Assert.Equal("assistant", secondMessages[1].GetProperty("role").GetString());
        using var pausedDocument = JsonDocument.Parse(pausedResponse);
        Assert.Equal(pausedDocument.RootElement.GetProperty("content").GetRawText(),
            secondMessages[1].GetProperty("content").GetRawText());
        Assert.Contains(logger.Messages, message => message.Contains("rounds=2", StringComparison.Ordinal) &&
            message.Contains("input_tokens=30", StringComparison.Ordinal) &&
            message.Contains("output_tokens=10", StringComparison.Ordinal) &&
            message.Contains("web_search_requests=3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task More_than_two_pause_turn_continuations_are_unreadable()
    {
        const string pause = "{\"content\":[{\"type\":\"server_tool_use\",\"id\":\"srvtoolu_test\",\"name\":\"web_search\",\"input\":{\"query\":\"test\"}}],\"stop_reason\":\"pause_turn\"}";
        var (service, handler, _) = CreateService(pause, pause, pause);

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal("The AI answer couldn't be read. Try again.", exception.Message);
        Assert.Equal(3, handler.Requests.Count);
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("refusal")]
    public async Task Other_unfinished_stop_reasons_are_unreadable(string stopReason)
    {
        var response = JsonSerializer.Serialize(new
        {
            content = new[] { new { type = "text", text = ValidAnswer } },
            stop_reason = stopReason
        });
        var (service, _, _) = CreateService(response);

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal("The AI answer couldn't be read. Try again.", exception.Message);
    }

    [Theory]
    [InlineData(401, "authentication_error", "Invalid key", "The AI service didn't accept the server's API key. Check ANTHROPIC_API_KEY.")]
    [InlineData(403, "permission_error", "Denied", "The AI service didn't accept the server's API key. Check ANTHROPIC_API_KEY.")]
    [InlineData(429, "rate_limit_error", "Slow down", "The AI service is busy right now. Try again in a minute.")]
    [InlineData(500, "api_error", "Internal", "The AI service is busy right now. Try again in a minute.")]
    [InlineData(529, "overloaded_error", "Overloaded", "The AI service is busy right now. Try again in a minute.")]
    [InlineData(400, "invalid_request_error", "Bad input", "The AI service couldn't handle the request.")]
    [InlineData(429, "rate_limit_error", "Monthly credit balance reached", "The AI account has no credit left or reached its monthly spend limit.")]
    [InlineData(400, "billing_error", "Monthly spend limit reached", "The AI account has no credit left or reached its monthly spend limit.")]
    public async Task Upstream_statuses_are_mapped_to_friendly_errors(int status, string errorType, string error,
        string expected)
    {
        var body = JsonSerializer.Serialize(new { error = new { type = errorType, message = error } });
        var (service, _, logger) = CreateService(new AnthropicSettings { ApiKey = FakeKey },
            (_, _) => Task.FromResult(JsonResponse(body, (HttpStatusCode)status)));

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal(502, exception.StatusCode);
        Assert.Equal(expected, exception.Message);
        Assert.Contains(logger.Messages, message => message.Contains(errorType, StringComparison.Ordinal));
        Assert.DoesNotContain(error, string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task Web_search_error_without_an_answer_is_reported_as_busy()
    {
        var body = JsonSerializer.Serialize(new
        {
            content = new[] { new { type = "web_search_tool_result", content = new { error_code = "unavailable" } } },
            stop_reason = "end_turn"
        });
        var (service, _, _) = CreateService(body);

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal("The AI service is busy right now. Try again in a minute.", exception.Message);
    }

    [Fact]
    public async Task Unreadable_text_after_search_errors_is_reported_as_busy()
    {
        var body = JsonSerializer.Serialize(new
        {
            content = new object[]
            {
                new { type = "web_search_tool_result", content = new { error_code = "too_many_requests" } },
                new { type = "text", text = "No usable answer" }
            },
            stop_reason = "end_turn"
        });
        var (service, _, _) = CreateService(body);

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal("The AI service is busy right now. Try again in a minute.", exception.Message);
    }

    [Fact]
    public async Task Timeout_is_distinguished_from_a_caller_cancellation()
    {
        var (timeoutService, _, timeoutLogger) = CreateService(new AnthropicSettings
        {
            ApiKey = FakeKey,
            TimeoutSeconds = 1
        }, NeverRespond);

        var timeout = await Assert.ThrowsAsync<AiDraftException>(() =>
            timeoutService.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal(504, timeout.StatusCode);
        Assert.Equal("The AI took too long. Try again.", timeout.Message);
        Assert.Contains(timeoutLogger.Messages, message => message.Contains("timeout", StringComparison.Ordinal));
        Assert.DoesNotContain(FakeKey, string.Join(" ", timeoutLogger.Messages));

        var (callerService, _, callerLogger) = CreateService(new AnthropicSettings
        {
            ApiKey = FakeKey,
            TimeoutSeconds = 10
        }, NeverRespond);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            callerService.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }, cancellation.Token));

        Assert.DoesNotContain(callerLogger.Messages, message => message.Contains("failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Secret_is_sent_only_in_the_request_header_and_never_appears_in_output_or_logs()
    {
        var (service, handler, logger) = CreateService(JsonReply(ValidAnswer,
            new CitationFixture("Study", "https://example.org/study")));

        var result = await service.DraftAsync(new AiTextDraftRequest { Name = "distinctive-animal-name" });
        var captured = Assert.Single(handler.Requests);
        var logText = string.Join(" ", logger.Messages);

        Assert.Equal(FakeKey, captured.ApiKey);
        Assert.DoesNotContain(FakeKey, captured.Body);
        Assert.DoesNotContain(FakeKey, JsonSerializer.Serialize(result));
        Assert.DoesNotContain(FakeKey, logText);
        Assert.DoesNotContain("x-" + "api-key:", logText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Authorization:", logText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("distinctive-animal-name", logText);
        Assert.DoesNotContain("The okapi lives in forests", logText);
        Assert.DoesNotContain("Its stripes help calves follow their mothers", logText);
        Assert.DoesNotContain("https://example.org/study", logText);
        Assert.DoesNotContain(AiTextDraftPrompt.System, logText);
        Assert.Contains(logger.Messages, message => message.Contains("HTTP 200", StringComparison.Ordinal) &&
            message.Contains("input_tokens=11", StringComparison.Ordinal) && message.Contains(" ms;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Error_body_and_animal_text_are_not_logged_or_returned()
    {
        var errorBody = JsonSerializer.Serialize(new
        {
            error = new { type = "rate_limit_error", message = $"Sensitive {FakeKey} distinctive-animal-name" }
        });
        var (service, _, logger) = CreateService(new AnthropicSettings { ApiKey = FakeKey }, (_, _) =>
            Task.FromResult(JsonResponse(errorBody, HttpStatusCode.TooManyRequests)));

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "distinctive-animal-name" }));

        Assert.DoesNotContain(FakeKey, exception.Message);
        Assert.DoesNotContain(FakeKey, string.Join(" ", logger.Messages));
        Assert.DoesNotContain("distinctive-animal-name", string.Join(" ", logger.Messages));
        Assert.DoesNotContain("Sensitive", string.Join(" ", logger.Messages));
    }

    [Fact]
    public async Task No_key_fails_before_an_upstream_request()
    {
        var (service, handler, logger) = CreateService(new AnthropicSettings(),
            (_, _) => throw new InvalidOperationException("The handler should not be called."));

        var exception = await Assert.ThrowsAsync<AiDraftException>(() =>
            service.DraftAsync(new AiTextDraftRequest { Name = "Okapi" }));

        Assert.Equal(503, exception.StatusCode);
        Assert.Equal("AI drafts aren't set up on the server yet.", exception.Message);
        Assert.Empty(handler.Requests);
        Assert.DoesNotContain(logger.Messages, message => message.Contains("failed", StringComparison.Ordinal));
    }

    private static (AiTextDraftService Service, CapturingHandler Handler, TestIucnLogger<AiTextDraftService> Logger)
        CreateService(params string[] responseBodies) => CreateService(new AnthropicSettings { ApiKey = FakeKey },
            responseBodies.Select(body => (Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>)
                ((_, _) => Task.FromResult(JsonResponse(body)))).ToArray());

    private static (AiTextDraftService Service, CapturingHandler Handler, TestIucnLogger<AiTextDraftService> Logger)
        CreateService(AnthropicSettings settings, params string[] responseBodies) => CreateService(settings,
            responseBodies.Select(body => (Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>)
                ((_, _) => Task.FromResult(JsonResponse(body)))).ToArray());

    private static (AiTextDraftService Service, CapturingHandler Handler, TestIucnLogger<AiTextDraftService> Logger)
        CreateService(AnthropicSettings settings,
            params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] replies)
    {
        var handler = new CapturingHandler(replies);
        var client = new HttpClient(handler) { BaseAddress = new Uri(settings.BaseUrl) };
        var logger = new TestIucnLogger<AiTextDraftService>();
        return (new AiTextDraftService(client, settings, logger), handler, logger);
    }

    private static HttpResponseMessage JsonResponse(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string JsonReply(string answer, params CitationFixture[] citations) => JsonReply(answer, citations,
        inputTokens: 11, outputTokens: 17, searches: 2);

    private static string JsonReply(string answer, CitationFixture[] citations, int inputTokens, int outputTokens,
        int searches)
    {
        var citationItems = citations.Select(citation => new
        {
            type = "web_search_result_location",
            title = citation.Title,
            url = citation.Url
        }).ToArray();
        return JsonSerializer.Serialize(new
        {
            content = new[] { new { type = "text", text = answer, citations = citationItems } },
            stop_reason = "end_turn",
            usage = new { input_tokens = inputTokens, output_tokens = outputTokens, server_tool_use = new { web_search_requests = searches } }
        });
    }

    private static string JsonReplyWithSearchResults(string answer, SearchResultFixture[] searchResults,
        CitationFixture[]? citations = null) => JsonSerializer.Serialize(new
    {
        content = new object[] { TextBlock(answer, citations ?? []), SearchResultBlock(searchResults) },
        stop_reason = "end_turn"
    });

    private static string JsonTextReply(string answer) => JsonSerializer.Serialize(new
    {
        content = new[] { TextBlock(answer) },
        stop_reason = "end_turn"
    });

    private static string AnswerWithSources(params string[] sourceUrls) => JsonSerializer.Serialize(new
    {
        noGoodSources = false,
        profile = "The okapi lives in forests. It browses leaves. Its stripes are distinctive.",
        funFact = "Its stripes help calves follow their mothers. The pattern is unique.",
        commonName = "Okapi",
        scientificName = "Okapia johnstoni",
        sourceUrls
    });

    private static string AnswerWithNullSources() => JsonSerializer.Serialize(new
    {
        noGoodSources = false,
        profile = "The okapi lives in forests. It browses leaves. Its stripes are distinctive.",
        funFact = "Its stripes help calves follow their mothers. The pattern is unique.",
        sourceUrls = (string[]?)null
    });

    private static object SearchResultBlock(params SearchResultFixture[] searchResults) => new
    {
        type = "web_search_tool_result",
        content = searchResults.Select(result => new
        {
            type = "web_search_result",
            title = result.Title,
            url = result.Url
        }).ToArray()
    };

    private static object TextBlock(string text, params CitationFixture[] citations) => new
    {
        type = "text",
        text,
        citations = citations.Select(citation => new
        {
            type = "web_search_result_location",
            title = citation.Title,
            url = citation.Url
        }).ToArray()
    };

    private static async Task<HttpResponseMessage> NeverRespond(HttpRequestMessage _, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        throw new InvalidOperationException();
    }

    private sealed record CitationFixture(string? Title, string Url);

    private sealed record SearchResultFixture(string? Title, string Url);

    private sealed record CapturedRequest(HttpMethod Method, Uri Uri, string Body, string? ApiKey,
        string? ApiVersion, string? ContentType, Dictionary<string, string> Headers);

    private sealed class CapturingHandler(
        IEnumerable<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> replies) : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _replies =
            new(replies);

        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var headers = request.Headers.ToDictionary(header => header.Key,
                header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri!, body,
                request.Headers.TryGetValues(ApiKeyHeaderName, out var key) ? key.Single() : null,
                request.Headers.TryGetValues("anthropic-version", out var version) ? version.Single() : null,
                request.Content?.Headers.ContentType?.MediaType, headers));
            if (_replies.Count == 0)
            {
                throw new InvalidOperationException("No mocked upstream response was configured.");
            }

            return await _replies.Dequeue()(request, cancellationToken);
        }
    }
}