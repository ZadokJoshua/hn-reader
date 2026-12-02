using HNReader.Core.Services.Logging;

namespace HNReader.Core.Tests.Services;

public sealed class LoggerLevelTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hnreader-log-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public async Task WarningLevel_DropsInformation_KeepsWarningsAndErrors()
    {
        var logger = new Logger(_dir) { MinLevel = LogLevel.Warning };

        logger.LogInformation("Test", "story list fetched");
        logger.LogWarning("Test", "favicon missing");
        logger.LogError("Test", "comments failed");
        await logger.FlushAsync();
        var path = logger.CurrentLogFilePath!;
        logger.Dispose();

        var text = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("story list fetched", text);
        Assert.Contains("favicon missing", text);
        Assert.Contains("comments failed", text);
    }
}
