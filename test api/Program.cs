using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

//builder.Services.AddAuthentication();
//builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.SetIsOriginAllowed(origin =>
              {
                  if (string.IsNullOrWhiteSpace(origin)) return false;

                  var uri = new Uri(origin);
                  return uri.Host == "site.fredcraft.online"
                      || uri.Host == "sites.google.com"
                      || uri.Host.EndsWith(".googleusercontent.com")
                      || (uri.Host == "localhost" && uri.Port == 3000);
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

// 32-byte (256-bit) key — replace with your own random 32 bytes for testing
byte[] aesKey = Convert.FromBase64String("MDEyMzQ1Njc4OWFiY2RlZjAxMjM0NTY3ODlhYmNkZWY=");

var app = builder.Build();
app.UseCors();

//app.UseAuthentication();
//app.UseAuthorization();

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

app.MapGet("/p", async Task<IResult> (string? url, HttpContext httpContext, IHttpClientFactory clientFactory, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var targetUri))
    {
        return Results.BadRequest(new { error = "Provide a valid absolute 'url' query parameter." });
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
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";

        httpContext.Response.StatusCode = (int)response.StatusCode;
        return Results.Bytes(bytes, contentType: contentType);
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

app.MapGet("/pe", async Task<IResult> (string? url, IHttpClientFactory clientFactory, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var targetUri))
    {
        return Results.BadRequest(new { error = "Provide a valid absolute 'url' query parameter." });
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
        byte[] plainBytes = await response.Content.ReadAsByteArrayAsync(ct);
        string contentType = response.Content.Headers.ContentType?.MediaType ?? "text/plain";

        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] tag = new byte[16];
        byte[] cipherBytes = new byte[plainBytes.Length];

        using var aesGcm = new AesGcm(aesKey, tag.Length);
        aesGcm.Encrypt(nonce, plainBytes, cipherBytes, tag);

        return Results.Json(new
        {
            statusCode = (int)response.StatusCode,
            contentType,
            nonce = Convert.ToBase64String(nonce),
            tag = Convert.ToBase64String(tag),
            ciphertext = Convert.ToBase64String(cipherBytes)
        });
    }
    catch (OperationCanceledException)
    {
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
    }
    catch (HttpRequestException ex)
    {
        return Results.Json(new { error = $"Upstream request failed: {ex.Message}" }, statusCode: StatusCodes.Status502BadGateway);
    }
});

app.Run();

public record Message(string name, string message);
