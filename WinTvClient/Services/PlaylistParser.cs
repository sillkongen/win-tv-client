using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using WinTvClient.Models;

namespace WinTvClient.Services;

public static class PlaylistParser
{
    static readonly Regex RxAttr  = new(@"([\w-]+)=""([^""]*)""", RegexOptions.Compiled);
    static readonly Regex RxGroup = new(@"#EXTGRP:\s*(.+)",       RegexOptions.Compiled);
    static readonly Regex RxNum   = new(@"tvg-chno=""(\d+)""",    RegexOptions.Compiled);

    public static List<Channel> Parse(string text)
    {
        var channels  = new List<Channel>();
        var lines     = text.Split('\n', StringSplitOptions.TrimEntries);
        int i         = 0;

        // Current track metadata
        string name = "", group = "", logo = "", tvgId = "";
        string userAgent = "", referrer = "";
        int?   number = null;

        void Reset()
        {
            name = group = logo = tvgId = userAgent = referrer = "";
            number = null;
        }

        while (i < lines.Length)
        {
            var line = lines[i++];
            if (line.StartsWith("#EXTINF:", StringComparison.Ordinal))
            {
                Reset();
                // Channel number from tvg-chno or the first integer after the comma
                var numMatch = RxNum.Match(line);
                if (numMatch.Success && int.TryParse(numMatch.Groups[1].Value, out int n))
                    number = n;

                // Named attributes
                foreach (Match m in RxAttr.Matches(line))
                {
                    var key = m.Groups[1].Value.ToLowerInvariant();
                    var val = m.Groups[2].Value;
                    switch (key)
                    {
                        case "tvg-name":   name   = val; break;
                        case "tvg-id":     tvgId  = val; break;
                        case "tvg-logo":   logo   = val; break;
                        case "group-title": group = val; break;
                        case "tvg-chno":   if (int.TryParse(val, out int c)) number = c; break;
                    }
                }

                // Display name is after the last comma
                var comma = line.LastIndexOf(',');
                if (comma >= 0)
                {
                    var display = line[(comma + 1)..].Trim();
                    if (!string.IsNullOrEmpty(display)) name = display;
                }
            }
            else if (line.StartsWith("#EXTGRP:", StringComparison.Ordinal))
            {
                group = line[8..].Trim();
            }
            else if (line.StartsWith("#EXTVLCOPT:", StringComparison.Ordinal))
            {
                var opt = line[11..].Trim();
                if (opt.StartsWith("http-user-agent=", StringComparison.OrdinalIgnoreCase))
                    userAgent = opt[16..];
                else if (opt.StartsWith("http-referrer=", StringComparison.OrdinalIgnoreCase))
                    referrer = opt[14..];
            }
            else if (!line.StartsWith('#') && (line.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                                            || line.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase)
                                            || line.StartsWith("rtsp", StringComparison.OrdinalIgnoreCase)))
            {
                // Handle url|User-Agent=... suffix
                var url = line;
                if (url.Contains('|'))
                {
                    var parts = url.Split('|', 2);
                    url = parts[0];
                    foreach (var part in parts[1].Split('&'))
                    {
                        var kv = part.Split('=', 2);
                        if (kv.Length == 2)
                        {
                            if (kv[0].Equals("User-Agent", StringComparison.OrdinalIgnoreCase))
                                userAgent = Uri.UnescapeDataString(kv[1]);
                            else if (kv[0].Equals("Referer", StringComparison.OrdinalIgnoreCase))
                                referrer = Uri.UnescapeDataString(kv[1]);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(name) || !string.IsNullOrEmpty(url))
                    channels.Add(new Channel(
                        string.IsNullOrEmpty(name) ? url : name,
                        url, group, number, logo, tvgId, userAgent, referrer));
                Reset();
            }
        }

        return channels;
    }

    public static async Task<List<Channel>> LoadAsync(string source, CancellationToken ct = default)
    {
        string text;
        if (source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 tv-client/1.0");
            text = await http.GetStringAsync(source, ct);

            // Servers often emit stream URLs with localhost/127.0.0.1 — only valid
            // on the server itself.  When the playlist came from a remote host, rewrite
            // those references so the client actually reaches the server.
            var uri = new Uri(source);
            if (!uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
                uri.Host != "127.0.0.1")
            {
                var actual    = $"{uri.Scheme}://{uri.Host}:{uri.Port}";
                var localPort = $":{uri.Port}";
                text = text.Replace($"http://localhost{localPort}",  actual, StringComparison.OrdinalIgnoreCase);
                text = text.Replace($"https://localhost{localPort}", actual, StringComparison.OrdinalIgnoreCase);
                text = text.Replace($"http://127.0.0.1{localPort}",  actual, StringComparison.OrdinalIgnoreCase);
                text = text.Replace($"https://127.0.0.1{localPort}", actual, StringComparison.OrdinalIgnoreCase);
            }
        }
        else
        {
            text = await File.ReadAllTextAsync(source, ct);
        }
        return await Task.Run(() => Parse(text), ct);
    }
}
