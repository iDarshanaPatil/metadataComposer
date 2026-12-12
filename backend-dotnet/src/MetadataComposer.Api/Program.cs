using System.Text.Json;
using System.Text.Json.Serialization;
using MetadataComposer.Configuration;
using MetadataComposer.Data;
using MetadataComposer.Endpoints;
using MetadataComposer.Infrastructure;
using MetadataComposer.Security;
using MetadataComposer.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddDotEnv();
var settings = AppSettings.Load(builder.Configuration);

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SecretCipher>();
builder.Services.AddSingleton<SessionTokens>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient<GoogleSignIn>(client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<UserAuthentication>();
builder.Services.AddScoped<CurrentUserAccessor>();
builder.Services.AddDbContext<MetadataDbContext>(options => options.UseNpgsql(settings.ConnectionString));

builder.Services.AddScoped<Scopes>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<VariableService>();
builder.Services.AddScoped<CopyService>();
builder.Services.AddScoped<ConfigService>();
builder.Services.AddScoped<WorkspaceCommands>();
builder.Services.AddScoped<WorkspaceQueries>();

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.PropertyNameCaseInsensitive = false;
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
});
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

var app = builder.Build();
await DatabaseMigrator.MigrateAsync(app.Services);

app.UseApiErrors();
app.UseRequestSafety(settings);
app.UseRouting();
app.UseUserAuthentication();
app.MapAuthEndpoints();
app.MapWorkspaceEndpoints();

app.Run();

public partial class Program;
