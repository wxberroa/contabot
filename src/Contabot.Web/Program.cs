using Microsoft.AspNetCore.DataProtection;
using Contabot.Application;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Infrastructure;
using Contabot.Infrastructure.Persistence;
using Contabot.Web.Components;
using Contabot.Infrastructure.Identity;
using Contabot.Web.Api;
using Contabot.Web.Api.Mcp;
using Contabot.Web.Services;
using Contabot.Domain.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Contabot")
    ?? throw new InvalidOperationException("Falta la cadena de conexión 'ConnectionStrings:Contabot'.");

// Las claves que cifran cookies y tokens antiforgery deben sobrevivir a los reinicios (p. ej. en Docker).
if (builder.Configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection().SetApplicationName("Contabot").PersistKeysToFileSystem(new DirectoryInfo(keysPath));

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(connectionString);
builder.Services.AddSingleton(TimeProvider.System);

// --- Seguridad -------------------------------------------------------------------------------
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddInfrastructureIdentity(connectionString).AddSignInManager();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/login";
    options.Cookie.Name = "contabot.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    // SameAsRequest: funciona en HTTP local; si la expones, ponla detrás de un proxy HTTPS.
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
});
// Integraciones: tokens Bearer en un esquema aparte, con un permiso (scope) por endpoint.
builder.Services.AddAuthentication()
    .AddScheme<AuthenticationSchemeOptions, ApiTokenAuthenticationHandler>(ApiAuth.Scheme, _ => { });

// Acceso con un proveedor OpenID Connect (opcional): solo se registra si hay Oidc:Authority y Oidc:ClientId.
var oidc = OidcSettings.From(builder.Configuration);
builder.Services.AddSingleton(oidc);
if (oidc.Enabled)
    builder.Services.AddAuthentication().AddOpenIdConnect(OidcLogin.Scheme, oidc.DisplayName, o =>
    {
        o.Authority = oidc.Authority;
        o.ClientId = oidc.ClientId;
        o.ClientSecret = oidc.ClientSecret.Length > 0 ? oidc.ClientSecret : null;
        o.RequireHttpsMetadata = oidc.RequireHttpsMetadata;
        o.SignInScheme = IdentityConstants.ExternalScheme;
        o.ResponseType = "code";
        o.UsePkce = true;
        o.MapInboundClaims = false;
        o.GetClaimsFromUserInfoEndpoint = true;
        o.SaveTokens = false;
        o.CallbackPath = "/signin-oidc";
        o.Scope.Clear();
        o.Scope.Add("openid");
        o.Scope.Add("profile");
        o.Scope.Add("email");
    });

// Seguro por defecto: todo exige sesión salvo lo marcado con [AllowAnonymous].
var authorization = builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
authorization.AddPolicy(ApiAuth.AnyTokenPolicy, policy => policy
    .AddAuthenticationSchemes(ApiAuth.Scheme)
    .RequireAuthenticatedUser());
foreach (var scope in Enum.GetValues<ApiScope>())
    authorization.AddPolicy(ApiAuth.PolicyFor(scope), policy => policy
        .AddAuthenticationSchemes(ApiAuth.Scheme)   // solo token: la cookie de sesión NO sirve en la API
        .RequireAuthenticatedUser()
        .RequireClaim(ApiAuth.ScopeClaim, ApiScopeNames.Of(scope)));

// Una petición mal formada devuelve un 400 limpio. Sin esto, en Desarrollo la página de excepciones
// reproduce las cabeceras de la petición, incluido el token Bearer.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddOpenApi("v1", o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info = new() { Title = "Contabot API", Version = "v1", Description = "Autenticación: cabecera Authorization: Bearer ctb_…" };
    return Task.CompletedTask;
}));

// Límite de peticiones SOLO para /api: por IP (frena la fuerza bruta contra tokens) y por token.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static bool IsApi(HttpContext c) => c.Request.Path.StartsWithSegments("/api") || c.Request.Path.StartsWithSegments(McpEndpoints.Path);
    static string? PublicIdOf(HttpContext c) =>
        ApiToken.TryParse(c.Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.OrdinalIgnoreCase).Trim(),
            out var id, out _) ? id : null;

    o.GlobalLimiter = PartitionedRateLimiter.CreateChained(
        PartitionedRateLimiter.Create<HttpContext, string>(c => IsApi(c)
            ? RateLimitPartition.GetFixedWindowLimiter($"ip:{c.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("no-api")),
        PartitionedRateLimiter.Create<HttpContext, string>(c => IsApi(c) && PublicIdOf(c) is { } id
            ? RateLimitPartition.GetFixedWindowLimiter($"token:{id}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetNoLimiter("no-token")));
});
if (builder.Configuration.GetValue("Hosting:ForwardedHeaders", false))
    builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
            | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto
            | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedHost;
        // El proxy suele vivir en otra red de Docker: se confía en cualquier origen, por eso solo con la opción activa
        // y con Contabot accesible únicamente a través del proxy.
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
builder.Services.AddScoped<Contabot.Web.Api.Mcp.McpToolbox>();
builder.Services.AddScoped<AppEvents>();
builder.Services.AddScoped<Loc>();
Contabot.Application.Abstractions.Tr.Provider = Loc.OfF;   // textos que genera la aplicación (avisos, lecturas, importaciones)
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<SystemActorFlag>();
builder.Services.AddScoped<ICurrentActor, CurrentActor>();
builder.Services.AddScoped<UserSession>();
builder.Services.AddSingleton<OnboardingGate>();
// Tras cambiar el rol de alguien o su contraseña, su sesión se invalida en como mucho un minuto.
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));
builder.Services.AddScoped<Contabot.Application.Notifications.ISecretProtector, DataProtectionSecretProtector>();
// Avisos en tiempo real hacia la app de Android (canal «App Android»), por SignalR en /api/v1/live.
builder.Services.AddSignalR();
builder.Services.AddSingleton<Contabot.Web.Api.AppPush>();
builder.Services.AddSingleton<Contabot.Application.Notifications.IAppPush>(sp => sp.GetRequiredService<Contabot.Web.Api.AppPush>());
builder.Services.AddHostedService<RecurringWorker>();
builder.Services.AddHostedService<PaymentReminderWorker>();
builder.Services.AddHttpClient(UpdateChecker.ClientName, c =>
{
    c.Timeout = TimeSpan.FromSeconds(15);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("Contabot");   // genérico: no identifica la instalación
    c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
});
builder.Services.AddSingleton<UpdateChecker>();
builder.Services.AddSingleton<Contabot.Application.Updates.IUpdateChecker>(sp => sp.GetRequiredService<UpdateChecker>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<UpdateChecker>());

var app = builder.Build();

if (builder.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<ContabotDbContext>();
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(db);
    await scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().Database.MigrateAsync();
    await IdentitySeeder.SeedAsync(scope.ServiceProvider);
    await OnboardingSeeder.SeedAsync(scope.ServiceProvider,
        usersExist: !await scope.ServiceProvider.GetRequiredService<IUserSetup>().IsSetupRequiredAsync());
}

// Símbolos y decimales de las monedas para toda la interfaz.
await using (var scope = app.Services.CreateAsyncScope())
    Fmt.Load(await scope.ServiceProvider.GetRequiredService<ICurrencyQueries>().ListAsync());

// Detrás de un proxy inverso con HTTPS (Cloudflare Tunnel, Caddy, Traefik, nginx…) hay que confiar en sus cabeceras
// X-Forwarded-*; si no, Contabot cree que habla en http://interno y genera enlaces/QR y cookies equivocados.
// Solo se activa por configuración: confiar en esas cabeceras sin proxy delante permitiría falsearlas.
if (builder.Configuration.GetValue("Hosting:ForwardedHeaders", false))
    app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}
// Las páginas de error son para la interfaz. En /api el código HTTP original debe llegar intacto:
// re-ejecutar un POST contra /not-found convertía un 403 en un 400 HTML.
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments(McpEndpoints.Path),
    web => web.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));
if (builder.Configuration.GetValue("Hosting:HttpsRedirection", true))
    app.UseHttpsRedirection();
// Idioma de la interfaz: cookie (la fija /idioma/{código}) y, si no, el del navegador; por defecto, español.
app.UseRequestLocalization(o =>
{
    var cultures = Languages.All.Select(l => l.Culture).ToArray();
    o.SetDefaultCulture(Languages.All[0].Culture).AddSupportedCultures(cultures).AddSupportedUICultures(cultures);
    o.RequestCultureProviders = [new CookieRequestCultureProvider(), new AcceptLanguageHeaderRequestCultureProvider()];
});
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<OnboardingRedirectMiddleware>();
app.UseAntiforgery();

app.MapStaticAssets().AllowAnonymous();
app.MapContabotApi();
app.MapContabotMcp();
if (oidc.Enabled) app.MapContabotOidc();
app.MapHub<Contabot.Web.Api.LiveHub>("/api/v1/live");
app.MapReceiptFiles();
app.MapExports();
app.MapOpenApi("/api/openapi.json"); // requiere sesión de usuario (política por defecto)
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

// Cambiar de idioma: guarda la elección en una cookie y, si hay sesión, en el usuario (para otros dispositivos).
app.MapGet("/idioma/{code}", async (string code, string? returnUrl, HttpContext http, UserManager<ApplicationUser> users) =>
{
    if (!Languages.IsSupported(code)) return Results.NotFound();
    LanguageCookie.Set(http, code);
    if (http.User.Identity?.IsAuthenticated == true && await users.GetUserAsync(http.User) is { } user)
    {
        user.Language = code;
        await users.UpdateAsync(user);
    }
    return Results.LocalRedirect(LocalRedirect.OrHome(returnUrl));
}).AllowAnonymous();

// Cerrar sesión: POST con antiforgery (un GET podría dispararse desde otra web).
// Los minimal APIs sin parámetros de formulario NO validan el token solos: se hace aquí de forma explícita.
app.MapPost("/logout", async (HttpContext http, IAntiforgery antiforgery, SignInManager<ApplicationUser> signIn) =>
{
    try
    {
        await antiforgery.ValidateRequestAsync(http);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest("Token antiforgery no válido.");
    }

    await signIn.SignOutAsync();
    return Results.LocalRedirect("/login");
}).RequireAuthorization();

await app.RunAsync();
