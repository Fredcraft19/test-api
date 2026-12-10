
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

var app = builder.Build();
app.UseCors();

//app.UseAuthentication();
//app.UseAuthorization();

app.MapPost("/test/post", (Message msg) =>
{
    return Results.Ok(new
    {
        status = "Recieved",
        message = $"Message recieved from Client: '{msg.name}: {msg.message}' v3"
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


app.Run();


public record Message(string name, string message);
private record NullRequest();