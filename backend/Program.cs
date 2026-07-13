using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using StoryMaker.Localization;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy => policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

builder.Services.AddSingleton<LocalizedStrings, FrenchLocalizedStrings>();
builder.Services.AddSingleton<LLMManager>();
builder.Services.AddSingleton(new DataStore(Path.Combine(builder.Environment.ContentRootPath, "data")));
builder.Services.AddSingleton<GameSession>();
builder.Services.AddEndpointsApiExplorer();

var app = builder.Build();
app.UseCors();
FrontendConnection.Register(app);
app.Run();
