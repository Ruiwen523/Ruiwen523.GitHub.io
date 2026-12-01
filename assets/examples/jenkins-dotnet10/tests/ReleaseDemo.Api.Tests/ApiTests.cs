using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using ReleaseDemo.Api;

namespace ReleaseDemo.Api.Tests;

public sealed class ApiTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient client;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ApiTests(WebApplicationFactory<Program> factory)
    {
        client = factory.CreateClient();
    }

    [Fact]
    public async Task Health_returns_healthy_status()
    {
        var response = await client.GetAsync("/health", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        // Failure demo: change only "healthy" to "broken" in a disposable Git fixture.
        Assert.Equal("healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Homepage_has_release_dashboard_and_reset_notice()
    {
        var response = await client.GetAsync("/", Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var html = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains("Release Console", html);
        Assert.Contains("/api/info", html);
        Assert.Contains("記憶體", html);
    }

    [Fact]
    public async Task Info_exposes_release_identity_and_stable_start_time()
    {
        var first = await client.GetFromJsonAsync<ReleaseMetadata>("/api/info", Token);
        var second = await client.GetFromJsonAsync<ReleaseMetadata>("/api/info", Token);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.False(string.IsNullOrWhiteSpace(first.Version));
        Assert.False(string.IsNullOrWhiteSpace(first.Commit));
        Assert.False(string.IsNullOrWhiteSpace(first.BuildNumber));
        Assert.False(string.IsNullOrWhiteSpace(first.Branch));
        Assert.False(string.IsNullOrWhiteSpace(first.Environment));
        Assert.NotEqual(default, first.GeneratedAt);
        Assert.Equal(first.StartedAt, second.StartedAt);
        Assert.InRange(first.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Todos_include_the_demo_workflow()
    {
        var items = await client.GetFromJsonAsync<TodoItem[]>("/api/todos", Token);
        Assert.NotNull(items);
        Assert.Contains(items, item => item.Id == 1 && item.Title == "Push a commit to Git" && item.IsComplete);
        Assert.Contains(items, item => item.Id == 3 && !item.IsComplete);
    }

    [Fact]
    public async Task Missing_todo_returns_not_found()
    {
        var response = await client.GetAsync("/api/todos/2147483647", Token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Creating_todo_returns_location_and_can_be_read_back()
    {
        var response = await client.PostAsJsonAsync("/api/todos", new { title = "Verify release 1.0.0" }, Token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        var created = await response.Content.ReadFromJsonAsync<TodoItem>(Token);
        Assert.NotNull(created);
        Assert.False(created.IsComplete);
        var stored = await client.GetFromJsonAsync<TodoItem>(response.Headers.Location, Token);
        Assert.Equal(created, stored);
    }

    [Fact]
    public async Task Creating_todo_trims_title()
    {
        var response = await client.PostAsJsonAsync("/api/todos", new { title = "  Review deployment  " }, Token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var item = await response.Content.ReadFromJsonAsync<TodoItem>(Token);
        Assert.Equal("Review deployment", item?.Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Missing_or_blank_title_returns_validation_problem(string? title)
    {
        var response = await client.PostAsJsonAsync("/api/todos", new { title }, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.True(body.GetProperty("errors").TryGetProperty("title", out _));
    }

    [Fact]
    public async Task Title_over_120_characters_is_rejected()
    {
        var response = await client.PostAsJsonAsync("/api/todos", new { title = new string('x', 121) }, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_is_rejected()
    {
        using var content = new StringContent("{invalid}", Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/todos", content, Token);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
