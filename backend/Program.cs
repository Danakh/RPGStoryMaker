using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Allow frontend to call this API from any origin (adjust for production)
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

app.UseCors();

// Swagger not configured to avoid adding external package references here.

app.MapPost("/api/message", (MessageRequest? req) =>
{
    if (req is null || string.IsNullOrWhiteSpace(req.Text))
        return Results.BadRequest(new { error = "Le champ 'text' est requis." });

    // Simple responder: echo with a timestamp. Replace with real AI/service as needed.
    var reply = $"Assistant: reçu '{req.Text}'.";
    var response = new MessageResponse { Reply = reply, ReceivedAt = DateTime.UtcNow };
    return Results.Ok(response);
});

app.Run();

public class MessageRequest
{
    public string? Text { get; set; }
}

public class MessageResponse
{
    public string? Reply { get; set; }
    public DateTime ReceivedAt { get; set; }
}
