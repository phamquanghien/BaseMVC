using BaseMVC.Infrastructure;
using BaseMVC.Application.Accounts;
using BaseMVC.Infrastructure.Identity;
using BaseMVC.WebUI.Auditing;
using BaseMVC.WebUI.Controllers.Admin;
using BaseMVC.Infrastructure.DatabaseBackups;
using BaseMVC.WebUI.Email;
using BaseMVC.WebUI.HealthChecks;
using BaseMVC.WebUI.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddHttpClient<IRecaptchaV3Verifier, RecaptchaV3Verifier>(client =>
    client.Timeout = TimeSpan.FromSeconds(8));
builder.Services.AddInfrastructure(builder.Configuration);
var microsoftAuthentication = builder.Configuration.GetSection("Authentication:Microsoft");
var tenantId = microsoftAuthentication["TenantId"];
var clientId = microsoftAuthentication["ClientId"];
var clientSecret = microsoftAuthentication["ClientSecret"];
var redirectUriValue = microsoftAuthentication["RedirectUri"];
var microsoftSettings = new[] { tenantId, clientId, clientSecret, redirectUriValue };
if (microsoftSettings.Any(value => !string.IsNullOrWhiteSpace(value))
    && microsoftSettings.Any(string.IsNullOrWhiteSpace))
{
    throw new InvalidOperationException(
        "Microsoft SSO requires Authentication:Microsoft:TenantId, ClientId, ClientSecret, and RedirectUri.");
}

if (microsoftSettings.All(value => !string.IsNullOrWhiteSpace(value)))
{
    if (!Uri.TryCreate(redirectUriValue, UriKind.Absolute, out var microsoftRedirectUri)
        || (microsoftRedirectUri.Scheme != Uri.UriSchemeHttps
            && !(microsoftRedirectUri.IsLoopback && microsoftRedirectUri.Scheme == Uri.UriSchemeHttp))
        || !string.Equals(microsoftRedirectUri.AbsolutePath, "/signin-oidc", StringComparison.Ordinal)
        || !string.IsNullOrEmpty(microsoftRedirectUri.Query)
        || !string.IsNullOrEmpty(microsoftRedirectUri.Fragment))
    {
        throw new InvalidOperationException(
            "Authentication:Microsoft:RedirectUri must be an HTTPS URL ending in /signin-oidc (HTTP is allowed for localhost).");
    }

    builder.Services.AddAuthentication()
        .AddOpenIdConnect("Microsoft", options =>
        {
            options.Authority = $"https://login.microsoftonline.com/{tenantId}/v2.0";
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
            options.SignInScheme = Microsoft.AspNetCore.Identity.IdentityConstants.ExternalScheme;
            options.CallbackPath = "/signin-oidc";
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.SaveTokens = false;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.Scope.Add("profile");
            options.Scope.Add("email");
            options.TokenValidationParameters.NameClaimType = "name";
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                context.ProtocolMessage.RedirectUri = microsoftRedirectUri.AbsoluteUri;
                return Task.CompletedTask;
            };
        });
}
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    var knownProxyAddresses = builder.Configuration
        .GetSection("ForwardedHeaders:KnownProxies")
        .Get<string[]>() ?? [];

    options.ForwardedHeaders = knownProxyAddresses.Length == 0
        ? ForwardedHeaders.None
        : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    for (var index = 0; index < knownProxyAddresses.Length; index++)
    {
        if (!IPAddress.TryParse(knownProxyAddresses[index], out var knownProxy))
        {
            throw new InvalidOperationException(
                $"ForwardedHeaders:KnownProxies:{index} must be a valid IP address.");
        }

        options.KnownProxies.Add(knownProxy);
    }
});
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection("Email"));
builder.Services.AddSingleton<IEmailSender, SmtpEmailSender>();
builder.Services.AddSingleton<IPasswordResetEmailSender>(serviceProvider =>
    serviceProvider.GetRequiredService<IEmailSender>());
builder.Services.AddHostedService<AuditLogRetentionService>();
builder.Services.AddRateLimiter(options =>
{
    var accountRateLimits = builder.Configuration
        .GetSection("RateLimits:Account")
        .Get<AccountRateLimitOptions>() ?? new AccountRateLimitOptions();
    accountRateLimits.Validate();

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    .ToString(CultureInfo.InvariantCulture);
        }

        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            "Bạn thao tác quá nhanh. Vui lòng thử lại sau.",
            cancellationToken);
    };
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var path = context.Request.Path.Value;
        var (policyName, permitLimit, windowSeconds) =
            context.Request.Method == HttpMethods.Post && string.Equals(
                path,
                AccountRateLimitPolicies.LoginPath,
                StringComparison.OrdinalIgnoreCase)
                ? (
                    AccountRateLimitPolicies.Login,
                    accountRateLimits.LoginPermitLimit,
                    accountRateLimits.LoginWindowSeconds)
                : context.Request.Method == HttpMethods.Post && string.Equals(
                    path,
                    AccountRateLimitPolicies.PasswordResetPath,
                    StringComparison.OrdinalIgnoreCase)
                    ? (
                        AccountRateLimitPolicies.PasswordReset,
                        accountRateLimits.PasswordResetPermitLimit,
                        accountRateLimits.PasswordResetWindowSeconds)
                    : context.Request.Method == HttpMethods.Post && string.Equals(
                        path,
                        "/Home/Lookup",
                        StringComparison.OrdinalIgnoreCase)
                        ? ("exam-lookup", 10, 60)
                    : (null, 0, 0);

        if (policyName is null)
        {
            return RateLimitPartition.GetNoLimiter("unlimited");
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            $"{policyName}:{GetRateLimitPartitionKey(context)}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromSeconds(windowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});
builder.Services
    .AddHealthChecks()
    .AddCheck(
        "self",
        () => HealthCheckResult.Healthy(),
        tags: ["live"])
    .AddCheck<SqliteReadinessHealthCheck>("sqlite", tags: ["ready"]);

var app = builder.Build();
_ = app.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;

await using (var scope = app.Services.CreateAsyncScope())
{
    var identitySeeder = scope.ServiceProvider.GetRequiredService<IdentitySeeder>();
    await identitySeeder.SeedAsync();
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.Use(async (context, next) =>
{
    await next();

    var statusCode = context.Response.StatusCode;
    if (statusCode is not (StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
        || context.Response.HasStarted
        || context.Response.ContentLength is not null)
    {
        return;
    }

    var returnUrl = $"{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
    context.Request.Path = $"/Account/StatusCodePage/{statusCode}";
    context.Request.QueryString = QueryString.Create("returnUrl", returnUrl);
    context.SetEndpoint(null);
    context.Response.ContentType = null;
    context.Response.ContentLength = null;
    await next();
});
app.UseRouting();
app.Use(async (context, next) =>
{
    var gate = context.RequestServices.GetRequiredService<DatabaseOperationGate>();
    var restore = context.GetEndpoint()?.Metadata.GetMetadata<DatabaseRestoreOperationAttribute>() is not null;
    await using var lease = restore
        ? await gate.EnterWriteAsync(context.RequestAborted)
        : await gate.EnterReadAsync(context.RequestAborted);
    await next();
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = WriteHealthStatusAsync
});
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = WriteHealthStatusAsync
});

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


app.Run();

static string GetRateLimitPartitionKey(HttpContext context) =>
    context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

static Task WriteHealthStatusAsync(HttpContext context, HealthReport report)
{
    context.Response.ContentType = "text/plain";
    return context.Response.WriteAsync(report.Status.ToString());
}

public partial class Program
{
}
