using System.Net;
using System.Threading.RateLimiting;
using Azure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using StarfleetLibrary.Core;
using StarfleetLibrary.Server;
using StarfleetLibrary.Server.Data;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 6 * 1024 * 1024);
builder.Services.AddDbContext<LibraryDatabase>(options =>
{
    if (builder.Configuration.GetConnectionString("Library") is { Length: > 0 } sql) options.UseSqlServer(sql);
    else if (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"))
        options.UseSqlite(builder.Configuration.GetConnectionString("LocalLibrary") ?? "Data Source=library.dev.db");
    else throw new InvalidOperationException("Configure the Azure SQL Library connection string before starting the service.");
});
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<SpreadsheetImports>();
builder.Services.AddSingleton<CoverStorage>();
builder.Services.AddSingleton<PublicCollectionPreviews>();
builder.Services.AddHttpClient("openLibraryIsbn");
builder.Services.AddHttpClient("titleLookup")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient("publisherIsbn")
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient("googleBooksIsbn").RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddTransient(services =>
{
    var clients = services.GetRequiredService<IHttpClientFactory>();
    return new StarfleetLibrary.Core.ISBNLookup(clients.CreateClient("openLibraryIsbn"), clients.CreateClient("publisherIsbn"),
        clients.CreateClient("googleBooksIsbn"), builder.Configuration["IsbnLookup:GoogleBooksApiKey"]);
});
builder.Services.AddHttpClient("coverLookup", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("StarfleetLibrary/1.0 (+https://github.com/CodingWithCalvin/Starfleet-Library)");
    client.DefaultRequestHeaders.Accept.ParseAdd("image/jpeg, image/png, image/webp");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient("gravatar").RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
AccountAuthentication.Configure(builder);
var protection = builder.Services.AddDataProtection().SetApplicationName("StarfleetLibrary.Server");
if (builder.Environment.IsProduction())
{
    var blob = builder.Configuration["DataProtection:BlobUri"] ?? throw new InvalidOperationException("Configure persistent data-protection storage.");
    var key = builder.Configuration["DataProtection:KeyUri"] ?? throw new InvalidOperationException("Configure the Key Vault encryption key.");
    var credential = new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned);
    protection.PersistKeysToAzureBlobStorage(new Uri(blob), credential).ProtectKeysWithAzureKeyVault(new Uri(key), credential);
}
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedFor;
    // Configure the Azure ingress proxy/network explicitly; never trust arbitrary forwarded headers.
    foreach (var proxy in builder.Configuration.GetSection("TrustedProxies").Get<string[]>() ?? []) options.KnownProxies.Add(IPAddress.Parse(proxy));
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    foreach (var (name, limit) in new[] { ("password", 30), ("write", 60) })
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true ? AccountAuthentication.UserId(context.User).ToString() : context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing")) { app.UseHsts(); app.UseHttpsRedirection(); }
if (builder.Configuration["Site:Origin"] is { Length: > 0 } configuredOrigin)
{
    if (!Uri.TryCreate(configuredOrigin, UriKind.Absolute, out var origin) || origin.Scheme != "https" || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0)
        throw new InvalidOperationException("Site:Origin must be the canonical HTTPS origin.");
    app.Use(async (context, next) =>
    {
        if (context.Request.Host.Host.Equals("www." + origin.Host, StringComparison.OrdinalIgnoreCase) && context.Request.Method is "GET" or "HEAD")
        {
            context.Response.Redirect(origin.GetLeftPart(UriPartial.Authority) + context.Request.PathBase + context.Request.Path + context.Request.QueryString, permanent: true);
            return;
        }
        await next();
    });
}
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    // Authorize the exact appearance bootstrap in index.html so it can run before the first paint.
    context.Response.Headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' 'sha256-QT/vthvfb5V6TOGOHqgyVotxjCZAKREFu4ptd4AQgE4=' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'";
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/auth")) context.Response.Headers.CacheControl = "no-store";
    else if (context.Request.Path == "/" || Path.GetExtension(context.Request.Path.Value) is ".html" or ".js" or ".css")
        context.Response.Headers.CacheControl = "no-cache";
    try { await next(); }
    catch (CatalogException error) { context.Response.StatusCode = error.Status; await context.Response.WriteAsJsonAsync(new ValidationIssue(error.Message, error.Field)); }
    catch (DbUpdateConcurrencyException) { context.Response.StatusCode = 409; await context.Response.WriteAsJsonAsync(new { error = "This record changed. Reload it before trying again." }); }
    catch (DbUpdateException error) { app.Logger.LogWarning(error, "A database write could not be committed"); context.Response.StatusCode = 409; await context.Response.WriteAsJsonAsync(new { error = "A conflicting record was saved. Reload before trying again." }); }
    catch (AntiforgeryValidationException) { context.Response.StatusCode = 403; await context.Response.WriteAsJsonAsync(new { error = "Refresh this page and try again." }); }
    catch (Exception error) when (error is HttpRequestException or TimeoutException)
    { app.Logger.LogWarning(error, "A remote lookup failed"); context.Response.StatusCode = 502; await context.Response.WriteAsJsonAsync(new { error = "The lookup provider is unavailable. Try again or enter the details manually." }); }
    catch (Exception error) when (!context.Response.HasStarted && !context.RequestAborted.IsCancellationRequested)
    { app.Logger.LogError(error, "Request failed"); context.Response.StatusCode = 500; await context.Response.WriteAsJsonAsync(new { error = "The service could not complete this request. Please try again." }); }
});
app.Use(CoverStorage.ProtectImageRequests);
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint() is not null && context.Request.Path.StartsWithSegments("/api") && context.Request.Method is not ("GET" or "HEAD" or "OPTIONS"))
    {
        var origin = context.Request.Headers.Origin.ToString();
        if (origin.Length > 0 && origin != $"{context.Request.Scheme}://{context.Request.Host}") { context.Response.StatusCode = 403; return; }
        if (context.Request.Path.StartsWithSegments("/api/account") || context.User.Identity?.IsAuthenticated == true)
            await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
    }
    await next();
});
app.UseDefaultFiles(); app.UseStaticFiles();
AccountAuthentication.Map(app);
ProfileEndpoints.Map(app);
CatalogEndpoints.Map(app);
ReferenceDirectory.Map(app);
CoverStorage.Map(app);
ModerationEndpoints.Map(app);
SpreadsheetImportEndpoints.Map(app);
CatalogWorkbookEndpoints.Map(app);
SharingEndpoints.Map(app);
PublicCollectionPreviews.Map(app);
app.MapGet("/health", async (LibraryDatabase db) => await db.Database.CanConnectAsync()
    ? Results.Ok(new { status = "ready" }) : Results.Json(new { status = "starting" }, statusCode: 503));
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LibraryDatabase>();
    if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
        await DevelopmentDatabase.InitializeAsync(db);
    await ReferenceDirectory.SeedAsync(db);
    await AuthorDirectory.BackfillAsync(db);
}
await app.RunAsync();
public partial class Program { }
