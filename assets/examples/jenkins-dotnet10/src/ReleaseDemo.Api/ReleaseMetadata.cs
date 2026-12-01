using System.Text.Json;

namespace ReleaseDemo.Api;

public sealed record ReleaseMetadata(
    string Version,
    string Commit,
    string BuildNumber,
    string Branch,
    string Environment,
    DateTimeOffset GeneratedAt,
    DateTimeOffset StartedAt)
{
    public static ReleaseMetadata Load(
        IConfiguration configuration,
        string contentRoot,
        string environmentName,
        DateTimeOffset startedAt)
    {
        var releasePath = Path.Combine(contentRoot, "release.json");
        var file = File.Exists(releasePath)
            ? JsonSerializer.Deserialize<ReleaseFile>(File.ReadAllText(releasePath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            : null;

        return new ReleaseMetadata(
            First(configuration["APP_VERSION"], file?.Version, "local"),
            First(configuration["APP_COMMIT"], file?.Commit, "working-tree"),
            First(configuration["APP_BUILD_NUMBER"], file?.BuildNumber, "local"),
            First(configuration["APP_BRANCH"], file?.Branch, "local"),
            First(configuration["ASPNETCORE_ENVIRONMENT"], file?.Environment, environmentName),
            file?.GeneratedAt ?? startedAt,
            startedAt);
    }

    private static string First(params string?[] values) =>
        values.First(value => !string.IsNullOrWhiteSpace(value))!;

    private sealed record ReleaseFile(
        string? Version,
        string? Commit,
        string? BuildNumber,
        string? Branch,
        string? Environment,
        DateTimeOffset? GeneratedAt);
}
