using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BambuMonitor.Services;

public sealed record VooltProduct(string Name, string Material, string Line, string Color, string? Hex,
    string Sku, int Grams, string Url)
{
    public string Label => $"{Color} · {Material} {Line} · {Grams:N0} g";
}

public static class VooltCatalog
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EXPOMIX-BAMBU/2.9 (catalog)");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html, application/xml");
        return client;
    }
    private static readonly Regex PageData = new(
        @"<script\b[^>]*data-component=['""]structured-data\.page['""][^>]*>(.*?)</script>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase);
    private static readonly Regex Weight = new(@"(\d+(?:[.,]\d+)?)\s*(kg|g)\s*$", RegexOptions.IgnoreCase);
    private static readonly string[] Excluded = ["abs", "engenharia", "resina", "resin", "grafeno", "fibra-de-carbono", "fibra-carbono", "carbon-fiber", "condutivo"];
    private static readonly (string Name, string Hex)[] Swatches =
    [
        ("crema marfil", "#D8C7AC"), ("gesso", "#E2DDD0"), ("marmorizado", "#BBB5A9"),
        ("alumínio", "#9AA1A7"), ("bronze", "#977450"), ("champagne", "#D7C4A5"), ("cobre", "#B77753"),
        ("inox", "#A2AAAD"), ("rose gold", "#BE877E"), ("fóssil", "#AAA08E"), ("carvão", "#37322E"),
        ("pinus", "#C8AB80"), ("tabaco", "#836048"),
        ("bege caucasiano", "#D6A887"), ("branco dental", "#F4F0E4"), ("cinza claro", "#B5BBC1"),
        ("azul cyan", "#17C2E5"), ("azul ciano", "#17C2E5"), ("azul marinho", "#263966"),
        ("rosa bebê", "#F6BBD1"), ("rosa bebe", "#F6BBD1"), ("verde militar", "#606544"),
        ("verde menta", "#9BD5B2"), ("verde limão", "#94CF38"), ("roxo ametista", "#855BA6"),
        ("vermelho vinho", "#873B50"), ("natural translúcido", "#DCE3DF"), ("caucasiano", "#D6A887"),
        ("dourado", "#C9A64D"), ("prata", "#ADB6C1"), ("grafite", "#464A50"), ("marfim", "#F0E3C8"),
        ("amarelo", "#F0C928"), ("laranja", "#F28535"), ("vermelho", "#CD3E3F"), ("caramelo", "#B67B48"),
        ("marrom", "#81543A"), ("azul", "#3267AD"), ("verde", "#328754"), ("roxo", "#754D9E"),
        ("lilás", "#B39AD1"), ("rosa", "#DF73A4"), ("cinza", "#868D95"), ("preto", "#25262A"),
        ("branco", "#F6F6F3"), ("bege", "#D7B899"), ("natural", "#DFE2DB"), ("pérola", "#E5DCCB")
    ];

    public static List<VooltProduct> Initial()
    {
        using var stream = typeof(VooltCatalog).Assembly.GetManifestResourceStream("BambuMonitor.Assets.VooltCatalog.json");
        return stream == null ? [] : JsonSerializer.Deserialize<List<VooltProduct>>(stream) ?? [];
    }

    public static async Task<(List<VooltProduct> Products, int Failed)> FetchAsync(CancellationToken token)
    {
        var xml = await Http.GetStringAsync("https://www.voolt3d.com.br/sitemap.xml", token);
        var urls = XDocument.Parse(xml).Descendants().Where(e => e.Name.LocalName == "loc")
            .Select(e => e.Value.Trim()).Where(IsProductUrl).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (urls.Length == 0) throw new InvalidDataException("O catálogo da loja não retornou produtos PLA ou PETG.");
        var products = new System.Collections.Concurrent.ConcurrentBag<VooltProduct>();
        int failed = 0;
        await Parallel.ForEachAsync(urls, new ParallelOptions { MaxDegreeOfParallelism = 6, CancellationToken = token },
            async (url, ct) =>
            {
                try
                {
                    var product = Parse(await Http.GetStringAsync(url, ct), url);
                    if (product != null) products.Add(product);
                    else Interlocked.Increment(ref failed);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested &&
                    ex is HttpRequestException or JsonException or TaskCanceledException)
                {
                    Interlocked.Increment(ref failed);
                }
            });
        return (products.OrderBy(p => p.Material).ThenBy(p => p.Line).ThenBy(p => p.Color)
            .DistinctBy(p => string.IsNullOrWhiteSpace(p.Sku) ? p.Url : p.Sku).ToList(), failed);
    }

    private static bool IsProductUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.Host is not ("voolt3d.com.br" or "www.voolt3d.com.br")) return false;
        var path = uri.AbsolutePath.ToLowerInvariant();
        return path.StartsWith("/produtos/") && Regex.IsMatch(path, @"(?:^|[-/])(?:pla|petg)(?:[-/]|$)") &&
            !Excluded.Any(path.Contains) && !Regex.IsMatch(path, @"(?:^|[-/])(?:kit|combo)(?:[-/]|$)");
    }

    internal static VooltProduct? Parse(string html, string url)
    {
        if (!IsProductUrl(url)) return null;
        var script = PageData.Match(html);
        if (!script.Success) return null;
        using var doc = JsonDocument.Parse(script.Groups[1].Value);
        if (!doc.RootElement.TryGetProperty("mainEntity", out var item)) return null;
        var name = WebUtility.HtmlDecode(item.GetProperty("name").GetString()) ?? "";
        var material = Regex.Match(name, @"^Filamento\s+(PLA|PETG)\b", RegexOptions.IgnoreCase);
        var weight = Weight.Match(name);
        if (!material.Success || !weight.Success) return null;
        var grams = double.Parse(weight.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        if (weight.Groups[2].Value.Equals("kg", StringComparison.OrdinalIgnoreCase)) grams *= 1000;
        if (Regex.IsMatch(name, @"grafeno|fibra de carbono|condutivo|engenharia", RegexOptions.IgnoreCase)) return null;
        var description = name[material.Length..weight.Index].Split('|')[0].Trim(' ', '-', '–');
        var lines = new[] { "Big Velvet", "V-Silk", "Velvet", "High Fluidity", "Wood", "Marble", "Metallic",
            "Neon", "Glow", "Rainbow", "Pastel", "Stone", "Pro", "Premium" };
        var line = lines.FirstOrDefault(x => Regex.IsMatch(description, $@"\b{Regex.Escape(x)}\b", RegexOptions.IgnoreCase)) ?? "Padrão";
        var color = Regex.Replace(description, @"^(HF|HS)\s+|\b(High Speed|High Fluidity|Premium)\b", "",
            RegexOptions.IgnoreCase);
        if (line != "Padrão") color = Regex.Replace(color, $@"\b{Regex.Escape(line)}\b", "", RegexOptions.IgnoreCase);
        color = Regex.Replace(color, @"\s{2,}", " ").Trim(' ', '-', '–');
        if (color.Length == 0) color = description;
        var normalized = color.ToLowerInvariant();
        var hex = Swatches.FirstOrDefault(x => Regex.IsMatch(normalized, $@"\b{Regex.Escape(x.Name)}\b")).Hex;
        var sku = item.TryGetProperty("sku", out var field) ? field.GetString() ?? "" : "";
        return new(name, material.Groups[1].Value.ToUpperInvariant(), line, color, hex, sku, (int)grams, url);
    }
}