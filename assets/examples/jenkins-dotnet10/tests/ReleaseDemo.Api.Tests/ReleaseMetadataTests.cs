using Microsoft.Extensions.Configuration;
using ReleaseDemo.Api;

namespace ReleaseDemo.Api.Tests;

public sealed class ReleaseMetadataTests : IDisposable
{
    private readonly string contentRoot = Path.Combine(Path.GetTempPath(), "release-demo-tests", Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset StartedAt = DateTimeOffset.Parse("2026-12-01T08:00:00Z");

    public ReleaseMetadataTests() => Directory.CreateDirectory(contentRoot);

    [Fact]
    public void Missing_release_file_uses_local_defaults()
    {
        var metadata = ReleaseMetadata.Load(new ConfigurationBuilder().Build(), contentRoot, "Development", StartedAt);
        Assert.Equal("local", metadata.Version);
        Assert.Equal("working-tree", metadata.Commit);
        Assert.Equal("local", metadata.BuildNumber);
        Assert.Equal("local", metadata.Branch);
        Assert.Equal("Development", metadata.Environment);
        Assert.Equal(StartedAt, metadata.GeneratedAt);
        Assert.Equal(StartedAt, metadata.StartedAt);
    }

    [Fact]
    public void Release_file_supplies_deployed_metadata()
    {
        WriteReleaseFile();
        var metadata = ReleaseMetadata.Load(new ConfigurationBuilder().Build(), contentRoot, "Production", StartedAt);
        Assert.Equal("1.2.3", metadata.Version);
        Assert.Equal("abcdef123456", metadata.Commit);
        Assert.Equal("42", metadata.BuildNumber);
        Assert.Equal("main", metadata.Branch);
        Assert.Equal("Staging", metadata.Environment);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T07:50:00Z"), metadata.GeneratedAt);
        Assert.Equal(StartedAt, metadata.StartedAt);
    }

    [Fact]
    public void Environment_settings_override_file_without_overwriting_generation_time()
    {
        WriteReleaseFile();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["APP_VERSION"] = "2.0.0",
            ["APP_COMMIT"] = "fedcba987654",
            ["APP_BUILD_NUMBER"] = "43",
            ["APP_BRANCH"] = "release/2.0",
            ["ASPNETCORE_ENVIRONMENT"] = "Production"
        }).Build();
        var metadata = ReleaseMetadata.Load(config, contentRoot, "Development", StartedAt);
        Assert.Equal("2.0.0", metadata.Version);
        Assert.Equal("fedcba987654", metadata.Commit);
        Assert.Equal("43", metadata.BuildNumber);
        Assert.Equal("release/2.0", metadata.Branch);
        Assert.Equal("Production", metadata.Environment);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T07:50:00Z"), metadata.GeneratedAt);
    }

    private void WriteReleaseFile() => File.WriteAllText(Path.Combine(contentRoot, "release.json"), """
        {
          "version": "1.2.3",
          "commit": "abcdef123456",
          "buildNumber": "42",
          "branch": "main",
          "environment": "Staging",
          "generatedAt": "2026-12-01T07:50:00Z"
        }
        """);

    public void Dispose()
    {
        // Only remove this instance's freshly created test directory.
        Directory.Delete(contentRoot, recursive: true);
    }
}
