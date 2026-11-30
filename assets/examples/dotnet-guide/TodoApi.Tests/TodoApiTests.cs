using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace TodoApi.Tests;

[TestClass]
public sealed class TodoApiTests
{
    private TodoApiFactory? factory;
    private HttpClient? client;

    private HttpClient Client => client ?? throw new InvalidOperationException("Test client is not initialized.");

    [TestInitialize]
    public async Task InitializeAsync()
    {
        factory = new TodoApiFactory();
        client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        await factory.MigrateDatabaseAsync();
    }

    [TestCleanup]
    public async Task CleanupAsync()
    {
        client?.Dispose();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Health_ReturnsOk()
    {
        using HttpResponseMessage response = await Client.GetAsync("/healthz");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task NewDatabase_ReturnsEmptyCollection()
    {
        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");

        Assert.IsNotNull(items);
        Assert.AreEqual(0, items.Count);
    }

    [TestMethod]
    public async Task Create_ReturnsLocationAndPersistsAcrossRequests()
    {
        using HttpResponseMessage response = await Client.PostAsJsonAsync("/todos",
            new { title = "  Learn .NET 10  ", isComplete = false });

        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        TodoResponse? created = await response.Content.ReadFromJsonAsync<TodoResponse>();
        Assert.IsNotNull(created);
        Assert.IsTrue(created.Id > 0);
        Assert.AreEqual("Learn .NET 10", created.Title);
        Assert.IsFalse(created.IsComplete);
        Assert.IsNotNull(response.Headers.Location);
        Assert.AreEqual($"/todos/{created.Id}", response.Headers.Location.OriginalString);

        // A fresh client makes another HTTP request and obtains a new scoped DbContext.
        Assert.IsNotNull(factory);
        using HttpClient reader = factory.CreateClient();
        TodoResponse? stored = await reader.GetFromJsonAsync<TodoResponse>($"/todos/{created.Id}");
        Assert.AreEqual(created, stored);
    }

    [TestMethod]
    public async Task Collection_ReturnsItemsInIdOrder()
    {
        TodoResponse first = await CreateTodoAsync("First");
        TodoResponse second = await CreateTodoAsync("Second", true);

        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");

        Assert.IsNotNull(items);
        CollectionAssert.AreEqual(new[] { first.Id, second.Id }, items.Select(item => item.Id).ToArray());
        Assert.AreEqual("Second", items[1].Title);
        Assert.IsTrue(items[1].IsComplete);
    }

    [TestMethod]
    public async Task Update_ReturnsNoContentAndSavesBothFields()
    {
        TodoResponse created = await CreateTodoAsync("Original");

        using HttpResponseMessage response = await Client.PutAsJsonAsync($"/todos/{created.Id}",
            new { title = "  Updated  ", isComplete = true });

        Assert.AreEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.AreEqual("", await response.Content.ReadAsStringAsync());
        TodoResponse? stored = await Client.GetFromJsonAsync<TodoResponse>($"/todos/{created.Id}");
        Assert.AreEqual(new TodoResponse(created.Id, "Updated", true), stored);
    }

    [TestMethod]
    public async Task Delete_RemovesItemAndSubsequentReadReturnsProblem()
    {
        TodoResponse created = await CreateTodoAsync("Delete me");

        using HttpResponseMessage deleted = await Client.DeleteAsync($"/todos/{created.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.AreEqual("", await deleted.Content.ReadAsStringAsync());

        using HttpResponseMessage missing = await Client.GetAsync($"/todos/{created.Id}");
        await AssertProblemAsync(missing, HttpStatusCode.NotFound);
        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");
        Assert.IsNotNull(items);
        Assert.AreEqual(0, items.Count);
    }

    [TestMethod]
    public async Task GetMissingItem_ReturnsNotFoundProblem()
    {
        using HttpResponseMessage response = await Client.GetAsync("/todos/999");

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task UpdateMissingItem_ReturnsNotFoundProblem()
    {
        using HttpResponseMessage response = await Client.PutAsJsonAsync("/todos/999",
            new { title = "Missing", isComplete = false });

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task DeleteMissingItem_ReturnsNotFoundProblem()
    {
        using HttpResponseMessage response = await Client.DeleteAsync("/todos/999");

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow(" \t ")]
    public async Task InvalidTitle_ReturnsValidationProblemWithoutChangingData(string? title)
    {
        TodoResponse original = await CreateTodoAsync("Keep this");

        using HttpResponseMessage create = await Client.PostAsJsonAsync("/todos",
            new { title, isComplete = false });
        await AssertTitleValidationAsync(create);
        using HttpResponseMessage update = await Client.PutAsJsonAsync($"/todos/{original.Id}",
            new { title, isComplete = true });
        await AssertTitleValidationAsync(update);

        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");
        Assert.IsNotNull(items);
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(original, items[0]);
    }

    [TestMethod]
    public async Task TitleLengthBoundary_Accepts120AndRejects121WithoutChangingData()
    {
        TodoResponse original = await CreateTodoAsync(new string('a', 120));
        string tooLong = new('a', 121);

        using HttpResponseMessage create = await Client.PostAsJsonAsync("/todos",
            new { title = tooLong, isComplete = false });
        await AssertTitleValidationAsync(create);
        using HttpResponseMessage update = await Client.PutAsJsonAsync($"/todos/{original.Id}",
            new { title = tooLong, isComplete = true });
        await AssertTitleValidationAsync(update);

        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");
        Assert.IsNotNull(items);
        Assert.AreEqual(1, items.Count);
        Assert.AreEqual(original, items[0]);
    }

    [TestMethod]
    public async Task MalformedJson_ReturnsBadRequestWithoutCreatingData()
    {
        using StringContent invalidJson = new("{\"title\":", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await Client.PostAsync("/todos", invalidJson);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        List<TodoResponse>? items = await Client.GetFromJsonAsync<List<TodoResponse>>("/todos");
        Assert.IsNotNull(items);
        Assert.AreEqual(0, items.Count);
    }

    [TestMethod]
    public async Task MalformedJson_InDevelopment_ReturnsBadRequestInsteadOfServerError()
    {
        await using TodoApiFactory developmentFactory = new("Development");
        using HttpClient developmentClient = developmentFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        await developmentFactory.MigrateDatabaseAsync();
        using StringContent invalidJson = new("{\"title\":", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await developmentClient.PostAsync("/todos", invalidJson);

        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        List<TodoResponse>? items = await developmentClient.GetFromJsonAsync<List<TodoResponse>>("/todos");
        Assert.IsNotNull(items);
        Assert.AreEqual(0, items.Count);
    }

    private async Task<TodoResponse> CreateTodoAsync(string title, bool isComplete = false)
    {
        using HttpResponseMessage response = await Client.PostAsJsonAsync("/todos", new { title, isComplete });
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        TodoResponse? created = await response.Content.ReadFromJsonAsync<TodoResponse>();
        Assert.IsNotNull(created);
        return created;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.AreEqual(expectedStatus, response.StatusCode);
        Assert.AreEqual("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.IsNotNull(problem);
        Assert.AreEqual((int)expectedStatus, problem.Status ?? 0);
        Assert.IsFalse(string.IsNullOrWhiteSpace(problem.Title));
    }

    private static async Task AssertTitleValidationAsync(HttpResponseMessage response)
    {
        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.IsTrue(document.RootElement.TryGetProperty("errors", out JsonElement errors));
        Assert.IsTrue(errors.TryGetProperty("title", out JsonElement messages));
        Assert.IsTrue(messages.GetArrayLength() > 0);
    }

    private sealed record TodoResponse(int Id, string Title, bool IsComplete);
}
