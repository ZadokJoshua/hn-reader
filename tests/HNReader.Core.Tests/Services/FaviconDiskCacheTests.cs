using System.Net;
using HNReader.Core.Constants;
using HNReader.Core.Services;

namespace HNReader.Core.Tests.Services;

public sealed class FaviconDiskCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hnreader-favicon-tests-" + Guid.NewGuid().ToString("N"));

    public FaviconDiskCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private sealed class IconHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };
            response.Content.Headers.ContentType = new("image/png");
            return Task.FromResult(response);
        }
    }

    private string WriteFile(string name, int bytes, DateTime lastWriteUtc)
    {
        var path = Path.Combine(_dir, name + ".bin");
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
        return path;
    }

    [Fact]
    public void Purge_DeletesExpiredFiles()
    {
        var expired = WriteFile("old", 10, DateTime.UtcNow - AppFileNames.FAVICON_DISK_TTL - TimeSpan.FromDays(1));
        var fresh = WriteFile("new", 10, DateTime.UtcNow);

        _ = new FaviconService(new HttpClient(new IconHandler()), _dir);

        Assert.False(File.Exists(expired));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void Purge_OverTheCap_DeletesOldestFirst()
    {
        var chunk = (int)(AppFileNames.FAVICON_DISK_MAX_BYTES / 4);
        var now = DateTime.UtcNow;
        var oldest = WriteFile("a", chunk, now.AddDays(-5));
        var older = WriteFile("b", chunk, now.AddDays(-4));
        var newer = WriteFile("c", chunk, now.AddDays(-3));
        var newest1 = WriteFile("d", chunk, now.AddDays(-2));
        var newest2 = WriteFile("e", chunk, now.AddDays(-1));

        var service = new FaviconService(new HttpClient(new IconHandler()), _dir);
        service.PurgeDiskCache();

        // 5 quarters is over the cap; dropping the single oldest brings it to exactly the cap.
        Assert.False(File.Exists(oldest));
        Assert.True(File.Exists(older));
        Assert.True(File.Exists(newer));
        Assert.True(File.Exists(newest1));
        Assert.True(File.Exists(newest2));
        Assert.True(Directory.EnumerateFiles(_dir, "*.bin").Sum(f => new FileInfo(f).Length) <= AppFileNames.FAVICON_DISK_MAX_BYTES);
    }

    [Fact]
    public async Task Normalizer_OutputIsWhatGetsCached()
    {
        byte[] small = [0x89, 0x50, 0x4E, 0x47, 9];
        var service = new FaviconService(new HttpClient(new IconHandler()), _dir, normalize: _ => small);

        var bytes = await service.GetFaviconAsync("example.com");

        Assert.Equal(small, bytes);
        var cached = Assert.Single(Directory.EnumerateFiles(_dir, "*.bin"));
        Assert.Equal(small, File.ReadAllBytes(cached));
    }

    [Fact]
    public async Task Normalizer_ThatThrows_KeepsTheOriginal()
    {
        var service = new FaviconService(new HttpClient(new IconHandler()), _dir,
            normalize: _ => throw new InvalidOperationException("not an image"));

        var bytes = await service.GetFaviconAsync("example.com");

        Assert.Equal(Png, bytes);
    }
}
