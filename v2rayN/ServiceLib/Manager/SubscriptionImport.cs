namespace ServiceLib.Manager;

public sealed record ImportOutcome(string Message, string? Group = null, int Count = 0, bool OfferDeviceId = false);

internal static class SubscriptionImport
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    internal static ProfileItem? DirectServer(string? input)
    {
        var link = input?.Trim() ?? "";
        if (link.Length is 0 or > 16384 || link.Any(char.IsWhiteSpace)) return null;
        var marker = link.IndexOf("://", StringComparison.Ordinal);
        if (marker <= 0) return null;
        var scheme = link[..marker].ToLowerInvariant();
        if (scheme is not ("naive" or "naive+https" or "naive+quic" or "hysteria2" or "hy2" or "anytls")) return null;
        try
        {
            var item = FmtHandler.ResolveConfig(scheme + link[marker..], out _);
            if (item == null || item.Port is < 1 or > 65535 || item.Password.IsNullOrEmpty() ||
                item.Address.IsNullOrEmpty() || item.Address is "0.0.0.0" or "::" || item.GetAllowInsecure()) return null;
            item.IsSub = false;
            item.CoreType = ECoreType.sing_box;
            item.StreamSecurity = Global.StreamSecurity;
            item.AllowInsecure = "false";
            if (item.Remarks.IsNullOrEmpty()) item.Remarks = item.ConfigType.ToString();
            return item;
        }
        catch (Exception) { return null; }
    }

    internal static string? Parse(string? input)
    {
        var text = input?.Trim() ?? "";
        if (text.Length is 0 or > 16384) return null;
        if (text.StartsWith('<') && text.EndsWith('>')) text = text[1..^1].Trim();
        var split = text.IndexOf("](", StringComparison.Ordinal);
        if (text.StartsWith('[') && text.EndsWith(')') && split > 0)
            text = text[(split + 2)..^1].Trim();
        if (text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '\\') ||
            !Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length != 0 || string.IsNullOrEmpty(uri.Host) ||
            !(uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback))) return null;
        // Keep the signed path and query verbatim. Fragments are not sent to the server.
        var end = text.IndexOf('#');
        return uri.Scheme + text[text.IndexOf(':')..(end < 0 ? text.Length : end)];
    }

    internal static string? Scope(string? url)
    {
        if (Parse(url) is not { } parsed || !parsed.StartsWith("https://", StringComparison.Ordinal)) return null;
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(parsed)));
    }

    internal static string DeviceId(string scope)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tropa", "SubscriptionIds");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, scope);
        if (!File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(Guid.NewGuid().ToString("D"));
        }
        return Guid.Parse(File.ReadAllText(path)).ToString("D");
    }

    internal static async Task<ImportOutcome> Run(Config config, string? input, bool proxy, CancellationToken token, bool allowDeviceId = false)
    {
        var url = Parse(input);
        if (url == null) return new("Вставьте одну ссылку подписки, начинающуюся с https://");
        if (!await Gate.WaitAsync(0)) return new("Подписка уже загружается");
        SubItem? created = null;
        try
        {
            var groups = await ConfigDbQuery.SubItems() ?? [];
            var item = groups.FirstOrDefault(x => Parse(x.Url) == url);
            if (item is { Enabled: false }) return new("Подписка отключена. Включите её в разделе подписок.");
            if (item == null)
            {
                var host = new Uri(url).IdnHost;
                var name = host;
                for (var n = 2; groups.Any(g => g.Remarks == name); n++) name = $"{host} ({n})";
                item = new SubItem { Id = "", Url = url, Remarks = name };
                if (await ConfigDbHandler.AddSubItem(item) != 0 || string.IsNullOrEmpty(item.Id))
                    return new("Не удалось сохранить подписку");
                created = item;
            }
            if (allowDeviceId && Scope(url) is { } scope && item.ConvertTarget.IsNullOrEmpty())
            {
                item.DeviceIdScope = scope;
                await SQLiteHelper.Instance.UpdateAsync(item);
            }
            var handler = new SubscriptionHandler(config, proxy, (_, _) => Task.CompletedTask) { DownloadToken = token };
            await handler.UpdateProcess(item.Id);
            var profiles = await ConfigDbQuery.ProfileItems(item.Id) ?? [];
            var count = profiles.Count(x => x.IsSub);
            if (handler.Imported && count > 0)
                return new($"{(created == null ? "Подписка обновлена" : "Подписка добавлена")} · {item.Remarks} · серверов {count}", item.Id, count);
            if (token.IsCancellationRequested) return new("Загрузка прервана. Можно повторить.");
            if (handler.ProviderMessage != null)
                return new(handler.ProviderMessage, OfferDeviceId: handler.OfferDeviceId);
            return new(handler.LastStatus switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "Провайдер отказал в доступе. Проверьте ссылку и срок подписки.",
                HttpStatusCode.NotFound or HttpStatusCode.Gone => "Подписка не найдена. Запросите актуальную ссылку.",
                null => "Нет ответа от провайдера. Проверьте сеть и повторите.",
                var code when (int)code >= 400 => $"Провайдер вернул ошибку HTTP {(int)code}. Повторите позже.",
                _ => "В ответе нет подходящих серверов. Проверьте ссылку или выберите формат v2rayN у провайдера."
            });
        }
        catch (OperationCanceledException) { return new("Загрузка прервана. Можно повторить."); }
        catch (Exception) { return new("Не удалось импортировать подписку. Проверьте сеть и ссылку."); }
        finally
        {
            try
            {
                if (created != null && (await ConfigDbQuery.ProfileItems(created.Id)) is { Count: 0 })
                    await SQLiteHelper.Instance.DeleteAsync(created);
            }
            finally { Gate.Release(); }
        }
    }
}
