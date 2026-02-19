using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Linq;
using StoryMaker;

var builder = WebApplication.CreateBuilder(args);

// Allow frontend to call this API from any origin (adjust for production)
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});


// Register a manager that encapsulates the LLM implementation.
builder.Services.AddSingleton<LLMManager>();

builder.Services.AddSingleton<GameService>();


builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();

app.UseCors();

// Delegate frontend static file serving and endpoint registration to FrontendConnection
FrontendConnection.Register(app);

app.Run();

// LocalLlmService moved to backend/LlamaService.cs to allow multiple model integrations.

