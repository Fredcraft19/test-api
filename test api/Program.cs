
var builder = WebApplication.CreateBuilder(args);

//builder.Services.AddAuthentication();
//builder.Services.AddAuthorization();

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.WithOrigins("https://site.fredcraft.online", "http://localhost:3000", "https://sites.google.com")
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
        message = $"Message recieved from Client: '{msg.name}: {msg.message}' v2"
    });
});


app.Run();


public record Message(string name, string message);