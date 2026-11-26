using System.Collections.Concurrent;
using System.Net.Http;
using WinTvClient.Models;

namespace WinTvClient.Services;

public enum StreamStatus { Unknown, Checking, Alive, Dead }

public class HealthChecker : IDisposable
{
    public const int MAX_WORKERS    = 24;
    public const int HOST_SEMAPHORE = 4;

    readonly ConcurrentDictionary<int, StreamStatus> _status = new();
    readonly ConcurrentDictionary<string, SemaphoreSlim> _hostSems = new();
    readonly SemaphoreSlim _globalSem = new(MAX_WORKERS, MAX_WORKERS);
    readonly CancellationTokenSource _cts = new();
    readonly HttpClient _http;

    public event Action<int, StreamStatus>? StatusChanged;

    public HealthChecker()
    {
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromSeconds(8),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 tv-client/1.0");
    }

    public StreamStatus Get(int index) =>
        _status.TryGetValue(index, out var s) ? s : StreamStatus.Unknown;

    public void Probe(int index, Channel channel)
    {
        _status[index] = StreamStatus.Checking;
        StatusChanged?.Invoke(index, StreamStatus.Checking);
        _ = ProbeAsync(index, channel);
    }

    public void ProbeAll(IReadOnlyList<Channel> channels)
    {
        _status.Clear();
        for (int i = 0; i < channels.Count; i++)
            Probe(i, channels[i]);
    }

    async Task ProbeAsync(int index, Channel channel)
    {
        var ct = _cts.Token;
        var host = "";
        try { host = new Uri(channel.Url).Host; } catch { }

        var hostSem = _hostSems.GetOrAdd(host, _ => new SemaphoreSlim(HOST_SEMAPHORE, HOST_SEMAPHORE));

        await _globalSem.WaitAsync(ct);
        await hostSem.WaitAsync(ct);
        try
        {
            var req = new HttpRequestMessage(HttpMethod.Head, channel.Url);
            if (!string.IsNullOrEmpty(channel.UserAgent))
                req.Headers.TryAddWithoutValidation("User-Agent", channel.UserAgent);
            if (!string.IsNullOrEmpty(channel.Referrer))
                req.Headers.TryAddWithoutValidation("Referer", channel.Referrer);

            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var status = resp.IsSuccessStatusCode || (int)resp.StatusCode == 403
                ? StreamStatus.Alive : StreamStatus.Dead;
            Set(index, status);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            Set(index, StreamStatus.Dead);
        }
        catch (Exception)
        {
            Set(index, StreamStatus.Dead);
        }
        finally
        {
            hostSem.Release();
            _globalSem.Release();
        }
    }

    void Set(int index, StreamStatus status)
    {
        _status[index] = status;
        StatusChanged?.Invoke(index, status);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _http.Dispose();
        _cts.Dispose();
    }
}
