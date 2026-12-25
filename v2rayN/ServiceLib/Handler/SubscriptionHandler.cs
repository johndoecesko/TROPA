namespace ServiceLib.Handler;

public class SubscriptionHandler(
    Config config,
    bool blProxy,
    Func<bool, string, Task> updateFunc)
{
    private readonly Config _config = config;
    private readonly bool _blProxy = blProxy;

    internal HttpStatusCode? LastStatus { get; private set; }
    internal string? ProviderMessage { get; private set; }
    internal bool OfferDeviceId { get; private set; }
    internal bool Imported { get; private set; }
    internal CancellationToken DownloadToken { get; init; }

    public async Task UpdateProcess(string subId)
    {
        Imported = false;
        ProviderMessage = null;
        OfferDeviceId = false;
        LastStatus = null;
        await updateFunc?.Invoke(false, ResUI.MsgUpdateSubscriptionStart);
        var subItem = await ConfigDbQuery.SubItems();

        if (subItem is not { Count: > 0 })
        {
            await updateFunc?.Invoke(false, ResUI.MsgNoValidSubscription);
            return;
        }

        await ConfigTextHandler.ResetDefaultServer();
        var successCount = 0;
        foreach (var item in subItem)
        {
            try
            {
                if (!IsValidSubscription(item, subId))
                {
                    continue;
                }

                var hashCode = $"{item.Remarks}->";
                if (!item.Enabled)
                {
                    await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgSkipSubscriptionUpdate}");
                    continue;
                }

                await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgStartGettingSubscriptions}");

                // The user's User-Agent goes first; panels that filter clients by User-Agent may
                // return nothing usable for it, so other common client UAs are tried once each.
                var userAgents = GetUserAgentCandidates(item.UserAgent);
                IReadOnlyDictionary<string, string>? metadataHeaders = null;
                var imported = false;
                for (var i = 0; i < userAgents.Count; i++)
                {
                    var userAgent = userAgents[i];
                    var isLastAttempt = i == userAgents.Count - 1;
                    if (i > 0)
                    {
                        await updateFunc?.Invoke(false, $"{hashCode}{string.Format(ResUI.MsgSubscriptionRetryUserAgent, userAgent)}");
                    }

                    using var processor = new SubscriptionHandlerProcessor(this, item, userAgent);

                    // Get all subscription content (main subscription + additional subscriptions)
                    var result = await processor.DownloadAllSubscriptions();
                    DownloadToken.ThrowIfCancellationRequested();
                    if (SubscriptionMetadataParser.Parse(processor.MainResponseHeaders).IsEmpty == false
                        && (metadataHeaders is null || result.IsNotEmpty()))
                    {
                        metadataHeaders = processor.MainResponseHeaders;
                    }

                    var placeholders = OnlyPlaceholders(result, out var mentionsId);
                    if (placeholders || processor.MainResponseHeaders.TryGetValue("x-hwid-not-supported", out var missing)
                        && (missing == "1" || string.Equals(missing, "true", StringComparison.OrdinalIgnoreCase)))
                    {
                        var needsId = mentionsId || processor.MainResponseHeaders.ContainsKey("x-hwid-not-supported");
                        OfferDeviceId = needsId && item.MoreUrl.IsNullOrEmpty() && !item.SendDeviceId && item.ConvertTarget.IsNullOrEmpty()
                            && SubscriptionImport.Scope(item.Url) != null;
                        ProviderMessage = OfferDeviceId
                            ? $"Провайдер {new Uri(item.Url).IdnHost} требует HWID. Разрешить передачу случайного ID этой подписки при загрузке и обновлениях? Это может занять место устройства."
                            : needsId ? "Провайдер не выдал серверы. Проверьте лимит устройств и поддержку HWID у провайдера."
                            : "Вместо серверов провайдер прислал служебные записи. Проверьте условия подписки.";
                        await updateFunc(false, hashCode + ProviderMessage);
                        break;
                    }

                    // Retrying only helps when the server answered; skip it on network errors.
                    var canRetry = !isLastAttempt && processor.MainResponseReceived;

                    // Process download result
                    if (await ProcessDownloadResult(item.Id, result, hashCode, reportFailure: !canRetry))
                    {
                        imported = true;
                        if (i > 0)
                        {
                            Logging.SaveLog($"UpdateSubscription: {item.Remarks} succeeded with User-Agent \"{userAgent}\"");
                            await updateFunc?.Invoke(false, $"{hashCode}{string.Format(ResUI.MsgSubscriptionUserAgentSucceeded, userAgent)}");
                        }
                        break;
                    }

                    if (!canRetry)
                    {
                        break;
                    }
                }

                if (imported)
                {
                    successCount++;
                }

                if (metadataHeaders is not null)
                {
                    await SaveMetadata(item.Id, metadataHeaders);
                }

                await updateFunc?.Invoke(false, "-------------------------------------------------------");
            }
            catch (Exception ex)
            {
                var hashCode = $"{item.Remarks}->";
                Logging.SaveLog($"UpdateSubscription: {ex.GetType().Name}");
                await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgFailedImportSubscription}");
                await updateFunc?.Invoke(false, "-------------------------------------------------------");
            }
        }

        Imported = successCount > 0;
        await updateFunc?.Invoke(successCount > 0, $"{ResUI.MsgUpdateSubscriptionEnd}");
    }

    internal static bool OnlyPlaceholders(string content, out bool mentionsId)
    {
        mentionsId = false;
        if (string.IsNullOrWhiteSpace(content)) return false;
        var text = content.Contains("://") ? content : Utils.Base64Decode(content);
        if (!text.Contains("0.0.0.0:1")) return false;
        var found = false;
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(line, UriKind.Absolute, out var uri) || uri.Scheme != "vless"
                || uri.Host != "0.0.0.0" || uri.Port != 1) return false;
            found = true;
            mentionsId |= Uri.UnescapeDataString(uri.Fragment).Contains("hwid", StringComparison.OrdinalIgnoreCase);
        }
        return found;
    }

    private bool IsValidSubscription(SubItem item, string subId)
    {
        var id = item.Id.TrimEx();
        var url = item.Url.TrimEx();

        if (id.IsNullOrEmpty() || url.IsNullOrEmpty())
        {
            return false;
        }

        if (subId.IsNotEmpty() && item.Id != subId)
        {
            return false;
        }

        if (!url.StartsWith(Global.HttpsProtocol) && !url.StartsWith(Global.HttpProtocol))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Alternative User-Agents tried, in order, when the configured one yields no servers.
    /// </summary>
    public static readonly IReadOnlyList<string> FallbackUserAgents =
    [
        "v2rayNG/1.9.0",
        "sing-box/1.12.0",
        "clash.meta",
    ];

    /// <summary>
    /// The configured User-Agent (or the app default) first, then <see cref="FallbackUserAgents"/>
    /// without duplicates.
    /// </summary>
    public static List<string> GetUserAgentCandidates(string? configuredUserAgent)
    {
        var first = configuredUserAgent.IsNullOrEmpty() ? Utils.GetVersion(false) : configuredUserAgent;
        var list = new List<string> { first };
        foreach (var userAgent in FallbackUserAgents)
        {
            if (!list.Contains(userAgent, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(userAgent);
            }
        }
        return list;
    }

    /// <summary>
    /// Stores provider metadata on the subscription. The user's own settings win: the provider's
    /// update interval is adopted only when auto-update is off (0), and the title only when the
    /// remarks are empty or just the URL.
    /// </summary>
    private static async Task SaveMetadata(string subId, IReadOnlyDictionary<string, string> headers)
    {
        try
        {
            var metadata = SubscriptionMetadataParser.Parse(headers);
            if (metadata.IsEmpty)
            {
                return;
            }

            var item = await ConfigDbQuery.GetSubItem(subId);
            if (item is null)
            {
                return;
            }
            ApplyMetadata(item, metadata, DateTimeOffset.Now.ToUnixTimeSeconds());
            await SQLiteHelper.Instance.UpdateAsync(item);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("UpdateSubscription metadata", ex);
        }
    }

    public static void ApplyMetadata(SubItem item, SubscriptionMetadata metadata, long now)
    {
        if (metadata.HasUserInfo)
        {
            item.UploadBytes = metadata.UploadBytes;
            item.DownloadBytes = metadata.DownloadBytes;
            item.TotalBytes = metadata.TotalBytes;
            item.ExpireAt = metadata.ExpireAt;
        }
        item.ProfileTitle = metadata.ProfileTitle ?? item.ProfileTitle;
        item.SupportUrl = metadata.SupportUrl;
        item.WebPageUrl = metadata.WebPageUrl;
        item.MetaUpdatedAt = now;

        // AutoUpdateInterval is stored in minutes.
        if (item.AutoUpdateInterval <= 0 && metadata.UpdateIntervalHours is > 0)
        {
            item.AutoUpdateInterval = metadata.UpdateIntervalHours.Value * 60;
        }

        if (metadata.ProfileTitle.IsNotEmpty()
            && (item.Remarks.IsNullOrEmpty() || item.Remarks.Trim() == item.Url?.Trim()))
        {
            item.Remarks = metadata.ProfileTitle;
        }
    }

    private async Task<bool> ProcessDownloadResult(string id, string result, string hashCode, bool reportFailure = true)
    {
        if (result.IsNullOrEmpty())
        {
            if (reportFailure)
            {
                await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgSubscriptionDecodingFailed}");
            }
            return false;
        }

        await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgGetSubscriptionSuccessfully}");

        await updateFunc?.Invoke(false, $"{hashCode}{ResUI.MsgStartParsingSubscription}");

        // Add servers to configuration
        var ret = await ConfigDbHandler.AddBatchServers(result, id, true);
        if (ret <= 0)
        {
            Logging.SaveLog("FailedImportSubscription");
        }

        // Update completion message
        if (ret > 0 || reportFailure)
        {
            await updateFunc?.Invoke(false, ret > 0
                ? $"{hashCode}{ResUI.MsgUpdateSubscriptionEnd}"
                : $"{hashCode}{ResUI.MsgFailedImportSubscription}");
        }

        return ret > 0;
    }

    private class SubscriptionHandlerProcessor : IDisposable
    {
        private readonly DownloadService[] _downloadServices;
        private readonly SubscriptionHandler _handler;
        private readonly SubItem _item;
        private readonly string _userAgent;

        /// <summary>Response headers of the main subscription URL (empty when unavailable).</summary>
        public IReadOnlyDictionary<string, string> MainResponseHeaders { get; private set; } =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True when the main subscription server answered at all.</summary>
        public bool MainResponseReceived { get; private set; }

        public SubscriptionHandlerProcessor(SubscriptionHandler handler, SubItem item, string userAgent)
        {
            _handler = handler;
            _item = item;
            _userAgent = userAgent;
            _downloadServices = CreateDownloadHandler();
        }

        private DownloadService[] CreateDownloadHandler()
        {
            if (!HttpRequestHeadersHelper.TryParse(_item.RequestHeaders, out var requestHeaders))
            {
                throw new FormatException(ResUI.SubRequestHeadersInvalid);
            }

            var userAgent = _userAgent;
            //var proxyDownloadService = new DownloadService
            //{
            //    GetHandlerFunc = () =>
            //        HttpRequestHeadersHelper.CreateHandler(HttpClientHelper.Instance.ProxyHandler, userAgent, "*/*",
            //            requestHeaders),
            //};
            //var directDownloadService = new DownloadService
            //{
            //    GetHandlerFunc = () =>
            //        HttpRequestHeadersHelper.CreateHandler(HttpClientHelper.Instance.DirectHandler, userAgent, "*/*",
            //            requestHeaders),
            //};
            //return _handler._blProxy
            //    ? [
            //        proxyDownloadService,
            //    directDownloadService,
            //    ]
            //    : [
            //        directDownloadService,
            //    proxyDownloadService,
            //    ];
            HttpMessageHandler handler;
            if (_item.SendDeviceId && _item.ConvertTarget.IsNullOrEmpty() && _item.MoreUrl.IsNullOrEmpty())
            {
                var direct = HttpClientHelper.CreateSocketsHttpHandler(_handler._blProxy);
                direct.AllowAutoRedirect = false;
                handler = direct;
                requestHeaders.TryAdd("X-Hwid", SubscriptionImport.DeviceId(_item.DeviceIdScope!));
                requestHeaders.TryAdd("X-Device-OS", Environment.OSVersion.Platform == PlatformID.Win32NT ? "Windows" : "Unix");
                requestHeaders.TryAdd("X-Device-Model", "Desktop");
                if (_item.UserAgent.IsNullOrEmpty()) userAgent = $"Tropa/{Utils.GetVersionInfo()}";
            }
            else handler = HttpClientHelper.Instance.CreateFallbackHandler(_handler._blProxy, new());
            var headersHandler = HttpRequestHeadersHelper.CreateHandler(handler, userAgent, "*/*", requestHeaders);
            return
            [
                new DownloadService
                {
                    Handler = headersHandler,
                    DisposeHandler = true,
                },
            ];
        }

        private async Task<DownloadStringResult> DownloadSubscriptionContent(string url)
        {
            //var result = await downloadServices[0].TryDownloadString(url);

            //// try other ways
            //if (result.IsNullOrEmpty())
            //{
            //    result = await downloadServices[1].TryDownloadString(url);
            //}
            DownloadStringResult? last = null;
            foreach (var downloadService in _downloadServices)
            {
                var result = await downloadService.TryDownloadStringWithHeaders(url, _handler.DownloadToken);
                if (!result.Content.IsNullOrEmpty())
                {
                    return result;
                }
                if (last is null || result.ResponseReceived)
                {
                    last = result;
                }
            }

            return last ?? new DownloadStringResult(null, new Dictionary<string, string>(), null);
        }

        public async Task<string> DownloadAllSubscriptions()
        {
            // Download main subscription content
            var result = await DownloadMainSubscription();

            // Process additional subscription links (if any)
            if (_item.ConvertTarget.IsNullOrEmpty() && _item.MoreUrl.TrimEx().IsNotEmpty())
            {
                result = await DownloadAdditionalSubscriptions(result);
            }

            return result;
        }

        private async Task<string> DownloadMainSubscription()
        {
            // Prepare subscription URL and download directly
            var url = Utils.GetPunycode(_item.Url.TrimEx());

            // If conversion is needed
            if (_item.ConvertTarget.IsNotEmpty())
            {
                var subConvertUrl = _handler._config.GuiItem.SubConvertUrl.IsNullOrEmpty()
                    ? Global.SubConvertUrls.FirstOrDefault()
                    : _handler._config.GuiItem.SubConvertUrl;

                url = string.Format(subConvertUrl!, Utils.UrlEncode(url));

                if (!url.Contains("target="))
                {
                    url += $"&target={_item.ConvertTarget}";
                }

                if (!url.Contains("config="))
                {
                    url += $"&config={Global.SubConvertConfig.FirstOrDefault()}";
                }
            }

            // Download and return result directly
            var result = await DownloadSubscriptionContent(url);
            _handler.LastStatus = result.StatusCode;
            MainResponseHeaders = result.Headers;
            MainResponseReceived = result.ResponseReceived;
            return result.Content ?? string.Empty;
        }

        private async Task<string> DownloadAdditionalSubscriptions(string mainResult)
        {
            var result = mainResult;

            // If main subscription result is Base64 encoded, decode it first
            if (result.IsNotEmpty() && Utils.IsBase64String(result))
            {
                result = Utils.Base64Decode(result);
            }

            // Process additional URL list
            var lstUrl = _item.MoreUrl.TrimEx().Split(",") ?? [];
            foreach (var it in lstUrl)
            {
                var url2 = Utils.GetPunycode(it);
                if (url2.IsNullOrEmpty())
                {
                    continue;
                }

                var additionalResult = (await DownloadSubscriptionContent(url2)).Content;

                if (additionalResult.IsNotEmpty())
                {
                    // Process additional subscription results, add to main result
                    if (Utils.IsBase64String(additionalResult))
                    {
                        result += Environment.NewLine + Utils.Base64Decode(additionalResult);
                    }
                    else
                    {
                        result += Environment.NewLine + additionalResult;
                    }
                }
            }

            return result;
        }

        public void Dispose()
        {
            foreach (var downloadService in _downloadServices)
            {
                downloadService.Dispose();
            }
        }
    }
}
