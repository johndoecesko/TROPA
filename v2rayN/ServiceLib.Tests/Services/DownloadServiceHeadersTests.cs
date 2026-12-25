namespace ServiceLib.Tests.Services;

public class DownloadServiceHeadersTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task TryDownloadString_ShouldSendCustomHeadersThroughBothDownloaders(bool useProxy, bool failFirstRequest)
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new SubscriptionHttpServer(failFirstRequest);
        const string json = """
            {
              "accept": "application/json",
              "user-agent": "CustomSubscriptionClient/1.0",
              "authorization": "Bearer test-token",
              "X-hwid": "test-device",
              "Cookie": "session=test",
              "Content-Type": "application/json"
            }
            """;
        await HttpRequestHeadersHelper.TryParse(json, out var headers).Should().BeTrue();
        IWebProxy? proxy = useProxy ? new WebProxy(server.Url) : null;
        var handler = proxy is null ? HttpClientHelper.Instance.DirectHandler : HttpClientHelper.CreateProxySocketsHttpHandler(proxy, new());
        var headersHandler = HttpRequestHeadersHelper.CreateHandler(handler, "CustomSubscriptionClient/1.0", "*/*", headers);
        using var service = new DownloadService
        {
            Handler = headersHandler,
            DisposeHandler = true,
        };
        var uri = new UriBuilder(useProxy ? "http://subscription.invalid/sub" : server.Url)
        {
            UserName = "user",
            Password = "password",
        }.Uri;

        var content = await service.TryDownloadString(uri.AbsoluteUri).WaitAsync(TimeSpan.FromSeconds(20));

        await content.Should().BeEqualTo(SubscriptionHttpServer.Body);
        await (server.Requests.Count >= (failFirstRequest ? 2 : 1)).Should().BeTrue();
        foreach (var request in server.Requests)
        {
            await request["Accept"].Should().BeEqualTo("application/json");
            await request["User-Agent"].Should().BeEqualTo("CustomSubscriptionClient/1.0");
            await request["Authorization"].Should().BeEqualTo("Bearer test-token");
            await request["X-hwid"].Should().BeEqualTo("test-device");
            await request["Cookie"].Should().BeEqualTo("session=test");
            await request["Content-Type"].Should().BeEqualTo("application/json");
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TryDownloadString_ShouldKeepDefaultAcceptUserAgentAndBasicAuth(bool failFirstRequest)
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new SubscriptionHttpServer(failFirstRequest);
        using var handler = HttpRequestHeadersHelper.CreateHandler(HttpClientHelper.CreateSocketsHttpHandler(false, new()), "ExistingClient/1.0", "*/*", null);
        var service = new DownloadService { Handler = handler };
        var helper = new DownloaderHelper { Handler = handler };
        var uri = new UriBuilder(server.Url) { UserName = "user", Password = "password" }.Uri;

        await (await service.TryDownloadString(uri.AbsoluteUri).WaitAsync(TimeSpan.FromSeconds(20))).Should().BeEqualTo(SubscriptionHttpServer.Body);
        await (await helper.DownloadStringAsync(uri.AbsoluteUri).WaitAsync(TimeSpan.FromSeconds(20))).Should().BeEqualTo(SubscriptionHttpServer.Body);
        foreach (var request in server.Requests)
        {
            await request["Accept"].Should().BeEqualTo("*/*");
            await request["User-Agent"].Should().BeEqualTo("ExistingClient/1.0");
            await request["Authorization"].Should().BeEqualTo("Basic dXNlcjpwYXNzd29yZA==");
            await request.ContainsKey("X-hwid").Should().BeFalse();
        }
    }

    [Test]
    public async Task TryDownloadString_ShouldNotShareHeadersWithOtherDownloads()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new SubscriptionHttpServer();
        var handler = HttpRequestHeadersHelper.CreateHandler(HttpClientHelper.CreateSocketsHttpHandler(false, new()), "TestClient/1.0", "*/*", new Dictionary<string, string> { ["X-hwid"] = "first-device" });
        using var subscription = new DownloadService
        {
            Handler = handler,
            DisposeHandler = true,
        };
        var ordinaryDownload = new DownloadService();

        await (await subscription.TryDownloadString(server.Url)).Should().BeEqualTo(SubscriptionHttpServer.Body);
        await (await ordinaryDownload.TryDownloadString(server.Url)).Should().BeEqualTo(SubscriptionHttpServer.Body);

        var requests = server.Requests.ToArray();
        await requests.Length.Should().BeEqualTo(2);
        await requests[0]["X-hwid"].Should().BeEqualTo("first-device");
        await requests[1].ContainsKey("X-hwid").Should().BeFalse();
        await requests[1].ContainsKey("Accept").Should().BeFalse();
    }

    [Test]
    public async Task TryDownloadStringWithHeaders_ShouldReturnBodyAndResponseHeaders()
    {
        await CertPemManager.Instance.Init(new Config { GuiItem = new GUIItem() });
        await using var server = new SubscriptionHttpServer(
            extraHeaders: "Subscription-Userinfo: upload=1; download=2; total=3; expire=4\r\nProfile-Title: base64:VGVzdA==\r\n");
        using var service = new DownloadService
        {
            Handler = HttpClientHelper.CreateSocketsHttpHandler(false, new()),
            DisposeHandler = true,
        };

        var result = await service.TryDownloadStringWithHeaders(server.Url).WaitAsync(TimeSpan.FromSeconds(20));

        await result.Content.Should().BeEqualTo(SubscriptionHttpServer.Body);
        await result.ResponseReceived.Should().BeTrue();
        await result.Headers["subscription-userinfo"].Should().BeEqualTo("upload=1; download=2; total=3; expire=4");

        var metadata = SubscriptionMetadataParser.Parse(result.Headers);
        await (metadata.TotalBytes == 3).Should().BeTrue();
        await metadata.ProfileTitle.Should().BeEqualTo("Test");
    }

    [Test]
    public async Task QuickImportParsesLinksWithoutChangingSignedParameters()
    {
        const string url = "https://provider.invalid/sub/a.b-c_d.e?auth=a%2Bb%3D&x=1";
        await SubscriptionImport.Parse($"  [link]({url})  ").Should().BeEqualTo(url);
        await SubscriptionImport.Parse($"<{url}#title>").Should().BeEqualTo(url);
        foreach (var bad in new[] { "", "abc", "file:///test", "https://", "https://user:pass@example.org",
                     "http://example.org/sub", url + "\n" + url })
            await (SubscriptionImport.Parse(bad) == null).Should().BeTrue();
    }

    [Test]
    [NotInParallel]
    public async Task QuickImportCreatesUpdatesAndKeepsLastGoodServers()
    {
        var config = CoreConfig.CoreConfigTestFactory.CreateConfig();
        CoreConfig.CoreConfigTestFactory.BindAppManagerConfig(config);
        TestDatabase.Initialize();
        await CertPemManager.Instance.Init(config);
        await using var server = new SubscriptionHttpServer();
        const string links = "vless://00000000-0000-0000-0000-000000000001@one.example.org:443?security=tls&type=tcp#One\n" +
            "vless://00000000-0000-0000-0000-000000000002@two.example.org:443?security=tls&type=tcp#Two";
        server.Content = Convert.ToBase64String(Encoding.UTF8.GetBytes(links));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var first = await SubscriptionImport.Run(config, server.Url, false, limit.Token);
        await first.Count.Should().BeEqualTo(2);
        var second = await SubscriptionImport.Run(config, server.Url, false, limit.Token);
        await second.Group.Should().BeEqualTo(first.Group);
        await second.Count.Should().BeEqualTo(2);
        await (await ConfigDbQuery.SubItems()).Count(x => x.Url == server.Url).Should().BeEqualTo(1);
        const string notice = "vless://00000000-0000-0000-0000-000000000003@0.0.0.0:1#Send%20HWID";
        server.Content = Convert.ToBase64String(Encoding.UTF8.GetBytes(notice));
        var blocked = await SubscriptionImport.Run(config, server.Url, false, limit.Token);
        await blocked.Message.Contains("HWID").Should().BeTrue();
        await blocked.Count.Should().BeEqualTo(0);
        await (await ConfigDbQuery.ProfileItems(first.Group!)).Count.Should().BeEqualTo(2);
        server.Content = links + "\n" + notice;
        await (await SubscriptionImport.Run(config, server.Url, false, limit.Token)).Count.Should().BeEqualTo(2);
        server.Content = "expired";
        var failed = await SubscriptionImport.Run(config, server.Url, false, limit.Token);
        await failed.Count.Should().BeEqualTo(0);
        await (await ConfigDbQuery.ProfileItems(first.Group!)).Count.Should().BeEqualTo(2);
        var invalid = await SubscriptionImport.Run(config, server.Url + "?bad", false, limit.Token);
        await invalid.Count.Should().BeEqualTo(0);
        await (await ConfigDbQuery.SubItems()).Any(x => x.Url == server.Url + "?bad").Should().BeFalse();
    }

    [Test]
    public async Task ConsentIsBoundToOneHttpsSubscription()
    {
        var item = new ServiceLib.Models.Entities.SubItem { Url = "https://example.org/a" };
        await item.SendDeviceId.Should().BeFalse();
        item.SendDeviceId = true;
        await item.SendDeviceId.Should().BeTrue();
        item.Url = "https://example.org/b";
        await item.SendDeviceId.Should().BeFalse();
        item.Url = "http://localhost/sub";
        item.SendDeviceId = true;
        await item.SendDeviceId.Should().BeFalse();
    }

    private sealed class SubscriptionHttpServer : IAsyncDisposable
    {
        public const string Body = "subscription-test-content";
        public string Content { get; set; } = Body;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cancellation = new();
        private readonly Task _serverTask;
        private readonly bool _failFirstRequest;
        private readonly string _extraHeaders;

        public string Url { get; }
        public ConcurrentQueue<Dictionary<string, string>> Requests { get; } = new();

        public SubscriptionHttpServer(bool failFirstRequest = false, string? extraHeaders = null)
        {
            _failFirstRequest = failFirstRequest;
            _extraHeaders = extraHeaders ?? string.Empty;
            _listener.Start();
            Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/subscription";
            _serverTask = ServeAsync();
        }

        private async Task ServeAsync()
        {
            var cancellationToken = _cancellation.Token;
            while (!cancellationToken.IsCancellationRequested)
            {
                using var client = await _listener.AcceptTcpClientAsync(cancellationToken);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(cancellationToken);
                if (requestLine == null)
                {
                    continue;
                }

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                while (await reader.ReadLineAsync(cancellationToken) is { Length: > 0 } line)
                {
                    var separator = line.IndexOf(':');
                    var name = line.Substring(0, separator);
                    var value = line.Substring(separator + 1).Trim();
                    headers[name] = headers.TryGetValue(name, out var previous) ? $"{previous}, {value}" : value;
                }
                Requests.Enqueue(headers);

                var status = _failFirstRequest && Requests.Count == 1 ? "503 Service Unavailable" : "200 OK";
                var body = requestLine.StartsWith("HEAD ") ? "" : Content;
                var response = $"HTTP/1.1 {status}\r\nContent-Length: {Content.Length}\r\nConnection: close\r\n{_extraHeaders}\r\n{body}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), cancellationToken);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _cancellation.CancelAsync();
            _listener.Stop();
            try
            {
                await _serverTask;
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                _cancellation.Dispose();
            }
        }
    }
}
