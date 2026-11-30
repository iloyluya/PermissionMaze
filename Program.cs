using System.Text.Json;
using System.Text.Json.Serialization;
using PermissionMaze.Domain;
using PermissionMaze.Engine;
using PermissionMaze.Models;
using PermissionMaze.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// Durum tek bir bellek içi dosya sisteminde tutulur; servisler durumsuzdur, Store kilitle korunur.
builder.Services.AddSingleton<PermissionEngine>();
builder.Services.AddSingleton<SecurityAnalyzer>();
builder.Services.AddSingleton<ScenarioService>();
builder.Services.AddSingleton<FileSystemStore>();
builder.Services.AddSingleton<TerminalCommandService>();
builder.Services.AddSingleton<ChallengeService>();
builder.Services.AddSingleton<DemoService>();

var app = builder.Build();

// Sanal dosya sistemi hataları (EACCES, ENOENT, EINVAL...) istemciye okunabilir 400 yanıtı olarak döner.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (VfsException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiError(ex.Message, ex.Code.ToString()));
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapControllers();

app.Run();
