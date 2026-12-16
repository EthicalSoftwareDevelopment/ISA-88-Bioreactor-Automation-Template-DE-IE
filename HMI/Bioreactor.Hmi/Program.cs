using System.Security.Claims;
using Bioreactor.Hmi.Components;
using Bioreactor.Hmi.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Shared live state (Redis) keeps the HMI stateless (FR-HA-05).
var redisConnection = builder.Configuration.GetValue<string>("Redis:ConnectionString") ?? "localhost:6379";
var redisOptions = ConfigurationOptions.Parse(redisConnection);
redisOptions.AbortOnConnectFail = false;
redisOptions.ConnectTimeout = 1000;
redisOptions.SyncTimeout = 1000;
var redis = await ConnectionMultiplexer.ConnectAsync(redisOptions);
builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
builder.Services.AddSingleton<LiveStateService>();
builder.Services.AddSingleton<CommandService>();
builder.Services.AddHttpClient<QuestDbService>(c => c.Timeout = TimeSpan.FromSeconds(10));

// Authentication / authorization (H5, FR-HMI-05): cookie auth; pages require a user.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o => { o.LoginPath = "/login"; o.AccessDeniedPath = "/login"; });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

var app = builder.Build();

// Behind Traefik (TLS terminates at the proxy): honour X-Forwarded-* (H4).
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

app.UseStaticFiles();
app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();

// Login / logout / health (anonymous endpoints).
// POST target is "/auth/login" (not "/login"): the static-SSR "/login" page also
// matches POST /login, which would otherwise raise AmbiguousMatchException.
app.MapPost("/auth/login", async (HttpContext ctx, IConfiguration cfg) =>
{
    var form = await ctx.Request.ReadFormAsync();
    var user = form["username"].ToString();
    var pass = form["password"].ToString();
    var ok = user.Length > 0
             && user == (cfg["Auth:Username"] ?? "operator")
             && pass == (cfg["Auth:Password"] ?? "operator");
    if (!ok) return Results.Redirect("/login?error=1");

    var identity = new ClaimsIdentity(
        new[] { new Claim(ClaimTypes.Name, user) },
        CookieAuthenticationDefaults.AuthenticationScheme);
    await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
    return Results.Redirect("/");
}).AllowAnonymous().DisableAntiforgery();

app.MapGet("/logout", async (HttpContext ctx) =>
{
    await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).AllowAnonymous();

app.MapGet("/health", () => Results.Ok(new { status = "ok", utc = DateTime.UtcNow })).AllowAnonymous();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

