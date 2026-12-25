namespace ServiceLib.Manager;

internal static class NetworkCheck
{
    internal static string Port(int port, bool own, IEnumerable<int> listening) =>
        port is < 1 or > 65535 ? "Недопустимый порт" :
        !listening.Contains(port) ? own ? $"Порт {port} не слушается" : $"Порт {port} свободен" :
        own ? $"Локальный прокси слушает порт {port}" : $"Порт {port} занят. Проверьте локальный порт до подключения.";

    internal static async Task<string> Probe(Uri uri, bool quic, CancellationToken token)
    {
        try
        {
            using var handler = HttpClientHelper.CreateSocketsHttpHandler(false);
            handler.AllowAutoRedirect = false;
            using var client = new HttpClient(handler);
            using var request = new HttpRequestMessage(HttpMethod.Get, uri)
            {
                Version = quic ? HttpVersion.Version30 : HttpVersion.Version11,
                VersionPolicy = HttpVersionPolicy.RequestVersionExact
            };
            var watch = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            return ServiceLib.ViewModels.StatusBarViewModel.AcceptResponse(uri, response.StatusCode)
                ? $"ответ за {watch.ElapsedMilliseconds} мс" : $"неожиданный HTTP {(int)response.StatusCode}";
        }
        catch (OperationCanceledException) { return "истекло время ожидания"; }
        catch (HttpRequestException e)
        {
            return e.HttpRequestError switch
            {
                HttpRequestError.NameResolutionError => "не удалось определить адрес DNS",
                HttpRequestError.SecureConnectionError => "ошибка TLS или сертификата",
                _ => "нет подтверждённого ответа"
            };
        }
        catch (Exception) { return "проверка недоступна на этой системе"; }
    }
}
