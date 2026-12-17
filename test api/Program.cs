using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.SetIsOriginAllowed(origin =>
              {
                  // Allow standalone local .html files (file:// sends Origin: "null" or omitted)
                  if (string.IsNullOrWhiteSpace(origin) || origin == "null")
                      return true;

                  if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                      return false;

                  return uri.Host == "site.fredcraft.online"
                      || uri.Host == "sites.google.com"
                      || uri.Host.EndsWith(".googleusercontent.com")
                      || uri.Host == "localhost"
                      || uri.Host == "127.0.0.1";
              })
              .AllowAnyHeader()
              .AllowAnyMethod();
    });
});

builder.Services.AddHttpClient("proxy", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("FredCraftRelay/1.0");
});

// 32-byte (256-bit) key — must match your frontend key
byte[] aesKey = Convert.FromBase64String("MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");

string EncryptUrlToQuery(string rawUrl)
{
    byte[] plain = Encoding.UTF8.GetBytes(rawUrl);
    byte[] nonce = RandomNumberGenerator.GetBytes(12);
    byte[] cipher = new byte[plain.Length];
    byte[] tag = new byte[16];

    using var aes = new AesGcm(aesKey, tag.Length);
    aes.Encrypt(nonce, plain, cipher, tag);

    byte[] combined = new byte[cipher.Length + tag.Length];
    Buffer.BlockCopy(cipher, 0, combined, 0, cipher.Length);
    Buffer.BlockCopy(tag, 0, combined, cipher.Length, tag.Length);

    return $"n={Uri.EscapeDataString(Convert.ToBase64String(nonce))}&d={Uri.EscapeDataString(Convert.ToBase64String(combined))}";
}

string RewriteCssUrls(string css, Uri baseUri)
{
    return Regex.Replace(css, @"url\(\s*(['""]?)(?!data:|blob:|javascript:|#)([^'""\)]+)\1\s*\)", match =>
    {
        string rawRef = match.Groups[2].Value.Trim();
        if (!Uri.TryCreate(baseUri, rawRef, out var resolved) || (resolved.Scheme is not ("http" or "https")))
            return match.Value;

        return $"url(\"https://api.fredcraft.online/pu?{EncryptUrlToQuery(resolved.ToString())}\")";
    }, RegexOptions.IgnoreCase);
}

string RewriteHtml(string html, Uri baseUri)
{
    html = Regex.Replace(
        html,
        @"\b(href|src)\s*=\s*(['""])(?!data:|blob:|javascript:|mailto:|#)([^'""]+)\2",
        match =>
        {
            string attr = match.Groups[1].Value;
            string quote = match.Groups[2].Value;
            string rawRef = match.Groups[3].Value.Trim();

            if (!Uri.TryCreate(baseUri, rawRef, out var resolved) || (resolved.Scheme is not ("http" or "https")))
                return match.Value;

            return $"{attr}={quote}https://api.fredcraft.online/pu?{EncryptUrlToQuery(resolved.ToString())}{quote}";
        },
        RegexOptions.IgnoreCase
    );

    html = Regex.Replace(
        html,
        @"\bstyle\s*=\s*(['""])([^'""]+)\1",
        match =>
        {
            string quote = match.Groups[1].Value;
            string styleBody = match.Groups[2].Value;
            return $"style={quote}{RewriteCssUrls(styleBody, baseUri)}{quote}";
        },
        RegexOptions.IgnoreCase
    );

    html = Regex.Replace(
        html,
        @"<style\b([^>]*)>(.*?)</style>",
        match => $"<style{match.Groups[1].Value}>{RewriteCssUrls(match.Groups[2].Value, baseUri)}</style>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline
    );

    return html;
}

var app = builder.Build();
app.UseCors();

app.MapPost("/test/post", (Message msg) =>
{
    return Results.Ok(new
    {
        status = "Recieved",
        message = $"Message recieved from Client: '{msg.name}: {msg.message}' v4.1"
    });
});

app.MapPost("/status/check", () =>
{
    return Results.Ok(new
    {
        status = "Online",
        message = "Server Online"
    });
});

app.MapGet("/pu", async Task<IResult> (string? n, string? d, HttpContext httpContext, IHttpClientFactory clientFactory, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(n) || string.IsNullOrWhiteSpace(d))
    {
        return Results.BadRequest(new { error = "Missing encrypted URL parameters 'n' and 'd'." });
    }

    string targetUrl;
    try
    {
        byte[] nonce = Convert.FromBase64String(n);
        byte[] combined = Convert.FromBase64String(d);

        const int tagSize = 16;
        if (nonce.Length != 12 || combined.Length < tagSize)
        {
            return Results.BadRequest(new { error = "Invalid encrypted URL payload." });
        }

        int cipherLen = combined.Length - tagSize;
        byte[] cipher = combined[..cipherLen];
        byte[] tag = combined[cipherLen..];
        byte[] plain = new byte[cipherLen];

        using var aes = new AesGcm(aesKey, tagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        targetUrl = Encoding.UTF8.GetString(plain);
    }
    catch (Exception)
    {
        return Results.BadRequest(new { error = "Failed to decrypt target URL." });
    }

    if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var targetUri))
    {
        return Results.BadRequest(new { error = "Decrypted value is not a valid absolute URL." });
    }

    if (targetUri.Scheme is not ("http" or "https"))
    {
        return Results.BadRequest(new { error = "Only http and https URLs are supported." });
    }

    if (targetUri.IsLoopback)
    {
        return Results.BadRequest(new { error = "Loopback addresses are not allowed." });
    }

    var client = clientFactory.CreateClient("proxy");

    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, targetUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*"));

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        string mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "application/octet-stream";
        string fullContentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

        httpContext.Response.StatusCode = (int)response.StatusCode;

        if (mediaType == "text/html")
        {
            string html = await response.Content.ReadAsStringAsync(ct);
            string rewritten = RewriteHtml(html, targetUri);
            return Results.Text(rewritten, contentType: fullContentType, statusCode: (int)response.StatusCode);
        }

        if (mediaType == "text/css")
        {
            string css = await response.Content.ReadAsStringAsync(ct);
            string rewrittenCss = RewriteCssUrls(css, targetUri);
            return Results.Text(rewrittenCss, contentType: fullContentType, statusCode: (int)response.StatusCode);
        }

        byte[] bytes = await response.Content.ReadAsByteArrayAsync(ct);
        return Results.Bytes(bytes, contentType: fullContentType);
    }
    catch (OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
    }
    catch (HttpRequestException ex)
    {
        httpContext.Response.StatusCode = StatusCodes.Status502BadGateway;
        return Results.Json(new { error = $"Upstream request failed: {ex.Message}" }, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.Run();

public record Message(string name, string message);
