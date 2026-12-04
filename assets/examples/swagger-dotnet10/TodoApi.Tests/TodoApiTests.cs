using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace TodoApi.Tests;

[TestClass]
public sealed class TodoApiTests
{
    [TestMethod]
    public async Task WriterCanCreateUpdateAndDelete_ReaderCanSeePersistedState()
    {
        await using var factory = new TodoApiFactory();
        using HttpClient writer = factory.CreateApiClient(factory.CreateToken(writer: true));
        using HttpClient reader = factory.CreateApiClient(factory.CreateToken());

        TodoResponse created = await CreateTodoAsync(writer);
        Assert.AreEqual("Review OpenAPI", created.Title);
        Assert.IsFalse(created.IsComplete);
        string location = $"/todos/{created.Id}";
        Assert.AreEqual(created, await reader.GetFromJsonAsync<TodoResponse>(location));

        using HttpResponseMessage update = await writer.PutAsJsonAsync(location,
            new { title = "Updated contract", isComplete = true });
        Assert.AreEqual(HttpStatusCode.NoContent, update.StatusCode);
        Assert.AreEqual("", await update.Content.ReadAsStringAsync());
        TodoResponse[]? completed = await reader.GetFromJsonAsync<TodoResponse[]>("/todos?isComplete=true");
        Assert.IsNotNull(completed);
        CollectionAssert.AreEqual(new[] { new TodoResponse(created.Id, "Updated contract", true) }, completed);
        await AssertEmptyListAsync(reader, "/todos?isComplete=false");

        using HttpResponseMessage delete = await writer.DeleteAsync(location);
        Assert.AreEqual(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.AreEqual("", await delete.Content.ReadAsStringAsync());
        using HttpResponseMessage missing = await reader.GetAsync(location);
        await AssertProblemAsync(missing, HttpStatusCode.NotFound);
        await AssertEmptyListAsync(reader);
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("malformed")]
    [DataRow("signature")]
    [DataRow("expired")]
    [DataRow("issuer")]
    [DataRow("audience")]
    public async Task InvalidOrMissingBearer_Returns401WithoutCreatingTodo(string scenario)
    {
        await using var factory = new TodoApiFactory();
        string? token = scenario switch
        {
            "missing" => null,
            "malformed" => "invalid-token",
            _ => factory.CreateToken(writer: true, invalid: scenario)
        };
        using HttpClient unauthorized = factory.CreateApiClient(token);
        using HttpClient reader = factory.CreateApiClient(factory.CreateToken());

        using HttpResponseMessage read = await unauthorized.GetAsync("/todos");
        AssertBearerChallenge(read);
        using HttpResponseMessage create = await unauthorized.PostAsJsonAsync("/todos",
            new { title = "Should not persist", isComplete = false });
        AssertBearerChallenge(create);
        await AssertEmptyListAsync(reader);
    }

    [TestMethod]
    public async Task ReaderCannotMutate_ExistingTodoStaysUnchanged()
    {
        await using var factory = new TodoApiFactory();
        using HttpClient writer = factory.CreateApiClient(factory.CreateToken(writer: true));
        using HttpClient reader = factory.CreateApiClient(factory.CreateToken());
        TodoResponse original = await CreateTodoAsync(writer);
        string location = $"/todos/{original.Id}";

        using HttpResponseMessage create = await reader.PostAsJsonAsync("/todos",
            new { title = "Unauthorized create", isComplete = false });
        using HttpResponseMessage update = await reader.PutAsJsonAsync(location,
            new { title = "Unauthorized update", isComplete = true });
        using HttpResponseMessage delete = await reader.DeleteAsync(location);

        Assert.AreEqual(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, update.StatusCode);
        Assert.AreEqual(HttpStatusCode.Forbidden, delete.StatusCode);
        TodoResponse[]? items = await reader.GetFromJsonAsync<TodoResponse[]>("/todos");
        Assert.IsNotNull(items);
        CollectionAssert.AreEqual(new[] { original }, items);
    }

    [TestMethod]
    public async Task InvalidInput_Returns400WithoutCreatingTodo()
    {
        await using var factory = new TodoApiFactory();
        using HttpClient writer = factory.CreateApiClient(factory.CreateToken(writer: true));

        foreach (string title in new[] { "  ", new string('a', 121) })
        {
            using HttpResponseMessage response = await writer.PostAsJsonAsync("/todos",
                new { title, isComplete = false });
            await AssertProblemAsync(response, HttpStatusCode.BadRequest);
            using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.IsTrue(problem.RootElement.GetProperty("errors").EnumerateObject().Any(
                error => error.Name.Equals("title", StringComparison.OrdinalIgnoreCase)));
        }
        await AssertEmptyListAsync(writer);
    }

    [TestMethod]
    public async Task OpenApiContract_DescribesAuthenticationInputAndOutcomes()
    {
        await using var factory = new TodoApiFactory();
        using HttpClient client = factory.CreateApiClient();
        using JsonDocument document = await client.GetFromJsonAsync<JsonDocument>("/openapi/v1.json")
            ?? throw new AssertFailedException("OpenAPI document is missing.");
        JsonElement contract = document.RootElement;
        Assert.StartsWith("3.1.", contract.GetProperty("openapi").GetString());
        JsonElement bearer = contract.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.AreEqual("http", bearer.GetProperty("type").GetString());
        Assert.AreEqual("bearer", bearer.GetProperty("scheme").GetString());

        JsonElement paths = contract.GetProperty("paths");
        JsonElement list = paths.GetProperty("/todos").GetProperty("get");
        Assert.IsTrue(list.GetProperty("parameters").EnumerateArray().Any(parameter =>
            parameter.GetProperty("in").GetString() == "query" && parameter.GetProperty("name").GetString() == "isComplete"));
        foreach (var (route, method, statusCodes) in new[]
        {
            ("/todos", "get", new[] { "200", "401" }),
            ("/todos", "post", new[] { "201", "400", "401", "403" }),
            ("/todos/{id}", "get", new[] { "200", "401", "404" }),
            ("/todos/{id}", "put", new[] { "204", "400", "401", "403", "404" }),
            ("/todos/{id}", "delete", new[] { "204", "401", "403", "404" })
        })
        {
            JsonElement operation = paths.GetProperty(route).GetProperty(method);
            Assert.IsTrue(operation.GetProperty("security").EnumerateArray().Any(
                requirement => requirement.TryGetProperty("Bearer", out _)), $"Missing bearer requirement for {method} {route}");
            foreach (string statusCode in statusCodes)
            {
                Assert.IsTrue(operation.GetProperty("responses").TryGetProperty(statusCode, out _),
                    $"Missing {statusCode} response for {method} {route}");
            }
        }

        JsonElement create = paths.GetProperty("/todos").GetProperty("post");
        JsonElement input = create.GetProperty("requestBody").GetProperty("content")
            .GetProperty("application/json").GetProperty("schema");
        if (input.TryGetProperty("$ref", out JsonElement reference))
        {
            string schemaName = reference.GetString()!.Split('/')[^1];
            input = contract.GetProperty("components").GetProperty("schemas").GetProperty(schemaName);
        }
        Assert.IsTrue(input.GetProperty("required").EnumerateArray().Any(name => name.GetString() == "title"));
        Assert.AreEqual(120, input.GetProperty("properties").GetProperty("title").GetProperty("maxLength").GetInt32());
        Assert.IsFalse(input.GetProperty("properties").TryGetProperty("id", out _));
        JsonElement responses = create.GetProperty("responses");
        _ = responses.GetProperty("201").GetProperty("content").GetProperty("application/json").GetProperty("schema");
        _ = responses.GetProperty("400").GetProperty("content").GetProperty("application/problem+json");
        if (paths.TryGetProperty("/healthz", out JsonElement health))
        {
            Assert.IsFalse(health.GetProperty("get").TryGetProperty("security", out JsonElement requirement)
                && requirement.GetArrayLength() != 0);
        }
    }

    [TestMethod]
    [DataRow("Development", HttpStatusCode.OK)]
    [DataRow("Production", HttpStatusCode.NotFound)]
    public async Task DocumentationExposure_MatchesEnvironment(string environment, HttpStatusCode expected)
    {
        await using var factory = new TodoApiFactory(environment);
        using HttpClient client = factory.CreateApiClient();
        using HttpResponseMessage health = await client.GetAsync("/healthz");
        using HttpResponseMessage json = await client.GetAsync("/openapi/v1.json");
        using HttpResponseMessage page = await client.GetAsync("/swagger/index.html");

        Assert.AreEqual(HttpStatusCode.OK, health.StatusCode);
        Assert.AreEqual(expected, json.StatusCode);
        Assert.AreEqual(expected, page.StatusCode);
        if (expected == HttpStatusCode.OK)
        {
            Assert.Contains("Swagger UI", await page.Content.ReadAsStringAsync());
        }
    }

    private static void AssertBearerChallenge(HttpResponseMessage response)
    {
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.IsTrue(response.Headers.WwwAuthenticate.Any(header => header.Scheme == "Bearer"));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.AreEqual(expectedStatus, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.IsNotNull(problem);
        Assert.AreEqual((int)expectedStatus, problem.Status.GetValueOrDefault());
    }

    private static async Task AssertEmptyListAsync(HttpClient client, string path = "/todos")
    {
        TodoResponse[]? items = await client.GetFromJsonAsync<TodoResponse[]>(path);
        Assert.IsNotNull(items);
        Assert.HasCount(0, items);
    }

    private static async Task<TodoResponse> CreateTodoAsync(HttpClient writer)
    {
        using HttpResponseMessage response = await writer.PostAsJsonAsync("/todos",
            new { title = "Review OpenAPI", isComplete = false });
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        TodoResponse? created = await response.Content.ReadFromJsonAsync<TodoResponse>();
        Assert.IsNotNull(created);
        Assert.IsGreaterThan(0, created.Id);
        Assert.IsNotNull(response.Headers.Location);
        Assert.AreEqual(new Uri(writer.BaseAddress!, $"/todos/{created.Id}"),
            new Uri(writer.BaseAddress!, response.Headers.Location));
        return created;
    }

    private sealed record TodoResponse(int Id, string Title, bool IsComplete);
}
