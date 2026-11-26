namespace WinTvClient.Models;

public record Channel(
    string Name,
    string Url,
    string Group      = "",
    int?   Number     = null,
    string Logo       = "",
    string TvgId      = "",
    string UserAgent  = "",
    string Referrer   = "");
