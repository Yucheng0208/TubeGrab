using System.Net;
using System.Net.Http;

namespace TubeGrab.Services;

public static class Http
{
    public static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    }) { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task<string> GetString(string url, params (string Name, string Value)[] headers) =>
        await (await Get(url, headers)).Content.ReadAsStringAsync();

    public static Task<HttpResponseMessage> Get(string url, params (string Name, string Value)[] headers)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (n, v) in headers) req.Headers.TryAddWithoutValidation(n, v);
        return Client.SendAsync(req);
    }

    public static async Task<JsonNode?> PostForm(string url, IEnumerable<KeyValuePair<string, string>> form, string? authorization = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        if (authorization != null) req.Headers.TryAddWithoutValidation("Authorization", authorization);
        using var resp = await Client.SendAsync(req);
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync());
    }

    public static string Query(params (string Key, string Value)[] items) =>
        string.Join("&", items.Select(i => Uri.EscapeDataString(i.Key) + "=" + Uri.EscapeDataString(i.Value)));
}
