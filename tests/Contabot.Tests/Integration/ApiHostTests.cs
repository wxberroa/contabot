using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Contabot.Application.Abstractions;
using Contabot.Application.Ai;
using Contabot.Application.Security;
using Contabot.Domain.Security;
using Contabot.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Contabot.Tests.Statements;

namespace Contabot.Tests.Integration;

/// <summary>El servidor completo (Program.cs, autenticación por token, rutas /api/v1) contra una base de datos temporal.</summary>
public sealed class ApiHost : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _server = Environment.GetEnvironmentVariable(RequiresDatabaseFactAttribute.Variable) ?? string.Empty;
    private readonly string _database = $"contabot_api_{Guid.NewGuid():N}";

    public bool Enabled => _server.Length > 0;
    public string FullToken { get; private set; } = string.Empty;
    public string ReadOnlyToken { get; private set; } = string.Empty;
    public string CategoriesToken { get; private set; } = string.Empty;   // propio: el límite de 60 peticiones por minuto es por token
    public string McpToken { get; private set; } = string.Empty;          // propio por el mismo límite de peticiones
    public FakeAi Ai { get; } = new();

    public sealed class FakeAi : IAiClient
    {
        public Func<AiRequest, IReadOnlyList<AiTool>, Func<AiToolCall, CancellationToken, Task<string>>, Task<AiReply>> Agent { get; set; } = (_, _, _) => Task.FromResult(AiReply.Ok("Hola."));
        public Task<AiReply> CompleteAsync(AiRequest request, CancellationToken ct = default) => Task.FromResult(AiReply.Ok("[]"));
        public Task<AiReply> CompleteWithToolsAsync(AiRequest request, IReadOnlyList<AiTool> tools, Func<AiToolCall, CancellationToken, Task<string>> run, CancellationToken ct = default) => Agent(request, tools, run);
        public Task<AiModels> ListModelsAsync(CancellationToken ct = default) => Task.FromResult(new AiModels(true, ["modelo-a", "modelo-b"], "modelo-a", null));
    }

    private sealed class Store : IAiSettingsStore
    {
        public Task<AiStored> LoadAsync(CancellationToken ct = default) => Task.FromResult(new AiStored(new AiConfig(true, AiProvider.Compatible, "modelo-a", "http://127.0.0.1:1", false, true), null));
        public Task SaveAsync(AiStored value, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Actors : ICurrentActor
    {
        public Actor Current { get; set; } = Actor.System;
        public Task<Actor> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);
    }

    private readonly Actors _actors = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Contabot", $"{_server};Database={_database}");
        builder.UseSetting("Hosting:HttpsRedirection", "false");
        builder.UseSetting("Oidc:Authority", "http://127.0.0.1:1");   // un proveedor que no existe: solo se prueba el cableado, no el viaje al proveedor
        builder.UseSetting("Oidc:ClientId", "contabot");
        builder.UseSetting("Oidc:DisplayName", "Authentik");
        builder.UseSetting("Oidc:RequireHttpsMetadata", "false");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHostedService>();                       // sin trabajos en segundo plano ni consultas a GitHub
            services.RemoveAll<ICurrentActor>();
            services.AddSingleton<ICurrentActor>(_actors);
            services.RemoveAll<IAiClient>();
            services.AddSingleton<IAiClient>(Ai);
            services.RemoveAll<IAiSettingsStore>();
            services.AddSingleton<IAiSettingsStore, Store>();
        });
    }

    public async Task InitializeAsync()
    {
        if (!Enabled) return;
        await using var scope = Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        Assert.True((await sp.GetRequiredService<IUserSetup>().CreateFirstUserAsync("Prueba", "api@example.com", "una-frase-larga-123")).IsSuccess);
        var user = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("api@example.com");
        _actors.Current = Actor.User(user!.Id, AppRole.Admin);

        var issue = sp.GetRequiredService<ICommandHandler<IssueApiTokenCommand, IssuedApiTokenResult>>();
        FullToken = (await issue.HandleAsync(new IssueApiTokenCommand("todo", Enum.GetValues<ApiScope>().Select(ApiScopeNames.Of).ToList(), 30))).Value.PlainText;
        CategoriesToken = (await issue.HandleAsync(new IssueApiTokenCommand("categorias", ["categories:read", "categories:write"], 30))).Value.PlainText;
        McpToken = (await issue.HandleAsync(new IssueApiTokenCommand("mcp", ["accounts:read", "categories:read", "transactions:read", "transactions:write", "summary:read", "stats:read"], 30))).Value.PlainText;
        ReadOnlyToken = (await issue.HandleAsync(new IssueApiTokenCommand("lectura", ["accounts:read", "transactions:read"], 30))).Value.PlainText;
    }

    public HttpClient Client(string? token)
    {
        var client = CreateClient();
        if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        if (!Enabled) return;
        await DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection($"{_server};Database=postgres");
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_database}\" WITH (FORCE)", admin);
        await cmd.ExecuteNonQueryAsync();
    }
}

public partial class ApiHostTests(ApiHost host) : IClassFixture<ApiHost>
{
    [GeneratedRegex("id=([0-9a-f-]{36})")]
    private static partial Regex DocumentId();

    private HttpClient Full() => host.Client(host.FullToken);

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonElement.Parse(await r.Content.ReadAsStringAsync());

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<Guid> NewAccount(HttpClient c, string name, string kind, decimal opening = 0, string? extra = null)
    {
        var r = await c.PostAsync("/api/v1/accounts", Body($$"""{"name":"{{name}}","kind":"{{kind}}","currency":"DOP","openingBalance":{{opening}}{{extra}}}"""));
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetGuid();
    }

    [RequiresDatabaseFact]
    public async Task Sin_token_o_con_un_token_falso_responde_401_y_una_ruta_desconocida_404()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client(null).GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client("ctb_falso_0000").GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Full().GetAsync("/api/v1/no-existe")).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Las_rutas_de_lectura_responden_con_el_token_adecuado()
    {
        var c = Full();
        foreach (var path in new[] { "server-info", "accounts", "currencies", "token", "updates", "categories", "transactions", "summary", "budgets", "upcoming?days=7", "stats?months=3" })
        {
            var r = await c.GetAsync($"/api/v1/{path}");
            Assert.True(r.IsSuccessStatusCode, $"{path}: {(int)r.StatusCode}");
        }
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/v1/accounts/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/api/v1/transactions/{Guid.NewGuid()}")).StatusCode);
    }

    private static async Task<JsonElement> Mcp(HttpClient c, string method, string? parameters = null)
    {
        var message = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\"" + (parameters is null ? "" : ",\"params\":" + parameters) + "}";
        var r = await c.PostAsync("/mcp", Body(message));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await Json(r);
    }

    private static string McpText(JsonElement reply) => reply.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    [RequiresDatabaseFact]
    public async Task El_servidor_mcp_exige_token_y_solo_ofrece_las_herramientas_del_permiso()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client(null).PostAsync("/mcp", Body("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await host.Client(host.McpToken).GetAsync("/mcp")).StatusCode);

        var names = (await Mcp(host.Client(host.ReadOnlyToken), "tools/list")).GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToArray();
        Assert.Equal(["list_accounts", "list_transactions"], names);

        var denied = await Mcp(host.Client(host.ReadOnlyToken), "tools/call", """{"name":"create_transaction","arguments":{}}""");
        Assert.True(denied.TryGetProperty("error", out _));

        var accepted = await host.Client(host.McpToken).PostAsync("/mcp", Body("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);

        var tooBig = new StringContent(new string('x', 70_000), Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await host.Client(host.McpToken).PostAsync("/mcp", tooBig)).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Un_asistente_consulta_y_registra_movimientos_por_mcp()
    {
        var c = host.Client(host.McpToken);
        Assert.Equal(8, (await Mcp(c, "tools/list")).GetProperty("result").GetProperty("tools").GetArrayLength());
        var account = await NewAccount(Full(), "Cuenta MCP", "checking", 1000);

        var created = await Mcp(c, "tools/call", $$$"""{"name":"create_transaction","arguments":{"type":"expense","date":"2026-01-10","amount":"250.5","accountId":"{{{account}}}","payee":"Colmado MCP"}}""");
        Assert.False(created.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.False(JsonElement.Parse(McpText(created)).GetProperty("replayed").GetBoolean());

        var accounts = await Mcp(c, "tools/call", """{"name":"list_accounts"}""");
        Assert.Contains("Cuenta MCP", McpText(accounts));

        var transactions = await Mcp(c, "tools/call", $$$"""{"name":"list_transactions","arguments":{"accountId":"{{{account}}}","from":"2026-01-01","take":"5"}}""");
        Assert.Contains("Colmado MCP", McpText(transactions));

        foreach (var tool in new[] { "list_categories", "get_summary", "get_budgets", "get_upcoming", "get_stats" })
        {
            var reply = await Mcp(c, "tools/call", $$"""{"name":"{{tool}}"}""");
            Assert.False(reply.GetProperty("result").GetProperty("isError").GetBoolean(), $"{tool}: {McpText(reply)}");
        }
        Assert.False((await Mcp(c, "tools/call", """{"name":"get_summary","arguments":{"month":"2026-01","currency":"DOP"}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.False((await Mcp(c, "tools/call", """{"name":"get_budgets","arguments":{"month":"2026-01","currency":"DOP"}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.False((await Mcp(c, "tools/call", """{"name":"get_upcoming","arguments":{"days":30}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.False((await Mcp(c, "tools/call", """{"name":"get_stats","arguments":{"months":3,"currency":"DOP"}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [RequiresDatabaseFact]
    public async Task Los_errores_de_una_herramienta_mcp_llegan_como_texto_para_el_asistente()
    {
        var c = host.Client(host.McpToken);
        foreach (var args in new[]
        {
            """{"type":"otro","date":"2026-01-10","amount":1,"accountId":"00000000-0000-0000-0000-000000000000"}""",
            """{"type":"expense","amount":1,"accountId":"00000000-0000-0000-0000-000000000000"}""",
            """{"type":"expense","date":"2026-01-10","accountId":"00000000-0000-0000-0000-000000000000"}""",
            """{"type":"expense","date":"2026-01-10","amount":1}""",
            """{"type":"expense","date":"2026-01-10","amount":1,"accountId":"00000000-0000-0000-0000-000000000000"}""",
        })
        {
            var reply = await Mcp(c, "tools/call", "{\"name\":\"create_transaction\",\"arguments\":" + args + "}");
            Assert.True(reply.GetProperty("result").GetProperty("isError").GetBoolean(), args);
        }
        Assert.True((await Mcp(c, "tools/call", """{"name":"get_summary","arguments":{"month":"enero"}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.True((await Mcp(c, "tools/call", """{"name":"get_budgets","arguments":{"month":"enero"}}""")).GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [RequiresDatabaseFact]
    public async Task El_acceso_con_oidc_esta_cableado_y_sin_sesion_externa_vuelve_al_login_con_un_aviso()
    {
        var client = host.CreateClient(new() { AllowAutoRedirect = false });
        var back = await client.GetAsync("/acceso/oidc/retorno?returnUrl=/cuentas");
        Assert.Equal(HttpStatusCode.Redirect, back.StatusCode);
        Assert.Equal("/login?error=oidc", back.Headers.Location!.OriginalString);

        var login = await host.CreateClient().GetStringAsync("/login?error=oidc-unknownuser");
        Assert.Contains("Authentik", login);
        Assert.Contains("/acceso/oidc", login);
        Assert.Contains("no tiene usuario", login);
    }

    [RequiresDatabaseFact]
    public async Task El_titular_de_una_cuenta_se_asigna_se_ve_en_la_api_y_se_quita()
    {
        var account = await NewAccount(Full(), "Cuenta con titular", "checking", 10);
        await using var scope = host.Services.CreateAsyncScope();
        var set = scope.ServiceProvider.GetRequiredService<ICommandHandler<Contabot.Application.Accounts.SetAccountHolderCommand, Contabot.Domain.Accounts.AccountId>>();
        var user = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync("api@example.com");

        Assert.True((await set.HandleAsync(new(new(account), user!.Id))).IsSuccess);
        var shown = await Json(await Full().GetAsync($"/api/v1/accounts/{account}"));
        Assert.Equal(user.Id, shown.GetProperty("holderId").GetString());
        Assert.Equal("Prueba", shown.GetProperty("holder").GetString());

        Assert.True((await set.HandleAsync(new(new(account), null))).IsSuccess);
        Assert.Equal(JsonValueKind.Null, (await Json(await Full().GetAsync($"/api/v1/accounts/{account}"))).GetProperty("holderId").ValueKind);

        Assert.True((await set.HandleAsync(new(new(account), "no-existe"))).IsFailure);
        Assert.True((await set.HandleAsync(new(new(Guid.NewGuid()), null))).IsFailure);
    }

    [RequiresDatabaseFact]
    public async Task El_orden_del_resumen_se_guarda_por_persona_y_el_de_fabrica_no_deja_fila()
    {
        await using var scope = host.Services.CreateAsyncScope();
        var layouts = scope.ServiceProvider.GetRequiredService<Contabot.Application.Planning.IHomeLayouts>();

        Assert.Equal(Contabot.Application.Planning.HomeLayout.AllBlocks, (await layouts.GetAsync("persona-1")).Order);

        var custom = Contabot.Application.Planning.HomeLayout.Default.MoveTo("recent", 0).Toggle("forecast");
        await layouts.SaveAsync("persona-1", custom);
        var back = await layouts.GetAsync("persona-1");
        Assert.Equal(custom.Order, back.Order);
        Assert.True(back.IsHidden("forecast"));
        Assert.Equal(Contabot.Application.Planning.HomeLayout.AllBlocks, (await layouts.GetAsync("persona-2")).Order);

        await layouts.SaveAsync("persona-1", custom.MoveTo("recent", 1).Toggle("forecast").MoveTo("recent", 4).MoveTo("recent", 4));
        await layouts.SaveAsync("persona-1", Contabot.Application.Planning.HomeLayout.Default);
        Assert.Equal(Contabot.Application.Planning.HomeLayout.AllBlocks, (await layouts.GetAsync("persona-1")).Order);
    }

    [RequiresDatabaseFact]
    public async Task Un_token_de_solo_lectura_no_puede_escribir()
    {
        var c = host.Client(host.ReadOnlyToken);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/v1/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/v1/accounts", Body("""{"name":"x","kind":"checking","currency":"DOP"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/v1/categories", Body("""{"name":"x"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/api/v1/summary")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.PostAsync("/api/v1/statements?name=a.pdf", new ByteArrayContent([1, 2, 3]))).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Cuentas_y_movimientos_se_crean_corrigen_y_borran_por_la_api()
    {
        var c = Full();
        var bank = await NewAccount(c, "Banco API", "checking", 1000);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/v1/accounts", Body("""{"name":"Tienda","kind":"expense","currency":"DOP"}"""))).StatusCode);
        Assert.True((await c.PatchAsync($"/api/v1/accounts/{bank}", Body("""{"name":"Banco API 2"}"""))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PatchAsync($"/api/v1/accounts/{Guid.NewGuid()}", Body("""{"name":"x"}"""))).StatusCode);
        Assert.Equal("Banco API 2", (await Json(await c.GetAsync($"/api/v1/accounts/{bank}"))).GetProperty("name").GetString());

        var create = () =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transactions") { Content = Body($$"""{"type":"expense","date":"2026-12-01","amount":250,"accountId":"{{bank}}","payee":"Colmado API"}""") };
            req.Headers.Add("Idempotency-Key", "clave-api-0001");
            return c.SendAsync(req);
        };
        var first = await create();
        Assert.True(first.StatusCode == HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        var id = (await Json(first)).GetProperty("id").GetGuid();
        var again = await create();
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True((await Json(again)).GetProperty("replayed").GetBoolean());

        Assert.Equal("Colmado API", (await Json(await c.GetAsync($"/api/v1/transactions/{id}"))).GetProperty("destinationName").GetString());
        Assert.True((await c.PatchAsync($"/api/v1/transactions/{id}", Body("""{"amount":300,"description":"corregido"}"""))).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PatchAsync($"/api/v1/transactions/{Guid.NewGuid()}", Body("""{"amount":1}"""))).StatusCode);
        Assert.Equal(300m, (await Json(await c.GetAsync($"/api/v1/transactions/{id}"))).GetProperty("amount").GetDecimal());

        var list = await Json(await c.GetAsync($"/api/v1/transactions?accountId={bank}&take=5&skip=0&search=corregido"));
        Assert.Single(list.EnumerateArray());

        Assert.True((await c.PutAsync($"/api/v1/accounts/{bank}/active", Body("""{"active":false}"""))).IsSuccessStatusCode);
        Assert.True((await c.PutAsync($"/api/v1/accounts/{bank}/active", Body("""{"active":true}"""))).IsSuccessStatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/v1/transactions/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/api/v1/transactions/{id}")).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Las_categorias_se_crean_editan_y_borran_por_la_api()
    {
        var c = host.Client(host.CategoriesToken);
        var created = await c.PostAsync("/api/v1/categories", Body("""{"name":"Mascotas","color":"#8D6E63"}"""));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await Json(created)).GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Conflict, (await c.PostAsync("/api/v1/categories", Body("""{"name":"mascotas"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/v1/categories", Body("""{"name":"Malo","color":"rojo"}"""))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/v1/categories", Body("""{"name":"  "}"""))).StatusCode);

        var edited = await Json(await c.PatchAsync($"/api/v1/categories/{id}", Body("""{"name":"Perros"}""")));
        Assert.Equal(("Perros", "#8D6E63"), (edited.GetProperty("name").GetString(), edited.GetProperty("color").GetString()));   // el color omitido se conserva
        Assert.Equal(HttpStatusCode.NotFound, (await c.PatchAsync($"/api/v1/categories/{Guid.NewGuid()}", Body("""{"name":"x"}"""))).StatusCode);

        Assert.Contains((await Json(await c.GetAsync("/api/v1/categories"))).EnumerateArray(), x => x.GetProperty("name").GetString() == "Perros");
        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/v1/categories/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.DeleteAsync($"/api/v1/categories/{id}")).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task La_ingesta_de_pagos_exige_clave_resuelve_la_tarjeta_y_avisa_de_duplicados()
    {
        var c = Full();
        var card = await NewAccount(c, "Tarjeta Ingesta", "creditCard", 0, ""","creditLimit":50000""");
        var body = $$"""{"amount":120.5,"merchant":"Cafetería Ingesta","accountId":"{{card}}"}""";

        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/v1/ingest", Body(body))).StatusCode); // sin Idempotency-Key

        HttpRequestMessage Ingest(string key, string json)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ingest") { Content = Body(json) };
            req.Headers.Add("Idempotency-Key", key);
            return req;
        }
        var firstIngest = await c.SendAsync(Ingest("notif-0001", body));
        Assert.True(firstIngest.StatusCode == HttpStatusCode.Created, await firstIngest.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(Ingest("notif-0001", body))).StatusCode);            // misma notificación: se repite, no se duplica
        Assert.Equal(HttpStatusCode.Conflict, (await c.SendAsync(Ingest("notif-0002", body))).StatusCode);      // otro aviso parecido: pide confirmar
        Assert.Equal(HttpStatusCode.Created, (await c.SendAsync(Ingest("notif-0003", body.Replace("}", ",\"allowDuplicate\":true}")))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.SendAsync(Ingest("notif-0004", body.Replace("}", ",\"direction\":\"otra\"}")))).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task El_chat_lista_modelos_responde_y_las_categorias_sugeridas_no_rompen_sin_pendientes()
    {
        var c = Full();
        var models = await Json(await c.GetAsync("/api/v1/chat/models"));
        Assert.True(models.GetProperty("succeeded").GetBoolean());

        host.Ai.Agent = (_, _, _) => Task.FromResult(AiReply.Ok("Gastaste poco."));
        var chat = await Json(await c.PostAsync("/api/v1/chat", Body("""{"question":"¿Cuánto gasté?","history":[{"fromUser":true,"text":"hola"}]}""")));
        Assert.True(chat.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Gastaste poco.", chat.GetProperty("text").GetString());

        var suggest = await c.PostAsync("/api/v1/categories/suggest", Body("{}"));
        Assert.True(suggest.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.PostAsync("/api/v1/transactions/categorize",
            Body($$"""{"transactionIds":["{{Guid.NewGuid()}}"],"categoryId":"{{Guid.NewGuid()}}"}"""))).StatusCode);
    }

    [RequiresDatabaseFact]
    public async Task Un_estado_de_cuenta_se_sube_se_desbloquea_se_concilia_en_el_chat_y_se_descarta()
    {
        var c = Full();
        var card = await NewAccount(c, "Tarjeta Estado", "creditCard", 0, ""","creditLimit":80000""");

        // sin contraseña
        var plain = await Json(await c.PostAsync("/api/v1/statements?name=estado.pdf", new ByteArrayContent(StatementTests.Plain)));
        Assert.Equal("ready", plain.GetProperty("state").GetString());

        // con contraseña: pendiente, mala, buena
        var locked = await Json(await c.PostAsync("/api/v1/statements?name=cifrado.pdf", new ByteArrayContent(StatementTests.Aes256)));
        Assert.Equal("needspassword", locked.GetProperty("state").GetString());
        var id = locked.GetProperty("id").GetGuid();
        Assert.Equal("wrongpassword", (await Json(await c.PostAsync($"/api/v1/statements/{id}/unlock", Body("""{"password":"mala"}"""))))
            .GetProperty("state").GetString());
        Assert.Equal("ready", (await Json(await c.PostAsync($"/api/v1/statements/{id}/unlock", Body("""{"password":"clave123"}"""))))
            .GetProperty("state").GetString());

        // el agente (de mentira) lee el estado y concilia contra la tarjeta
        host.Ai.Agent = async (request, _, run) =>
        {
            var docId = DocumentId().Match(request.User).Groups[1].Value;
            var read = await run(new AiToolCall("1", "leer_estado_cuenta", $$"""{"documento":"{{docId}}"}"""), default);
            Assert.Contains("NETFLIX", read, StringComparison.OrdinalIgnoreCase);
            await run(new AiToolCall("2", "conciliar_estado", """
                {"cuenta":"Tarjeta Estado","movimientos":[{"fecha":"2026-12-08","descripcion":"NETFLIX.COM","monto":629,"tipo":"cargo"},
                 {"fecha":"2026-12-12","descripcion":"PAGO RECIBIDO","monto":10000,"tipo":"pago"}]}
                """), default);
            return AiReply.Ok("Conciliado.");
        };
        var question = $"Concilia\\n[Documento adjunto: id={id}, archivo=\\\"cifrado.pdf\\\", 1 fragmentos]";
        var chat = await Json(await c.PostAsync("/api/v1/chat", Body($$"""{"question":"{{question}}"}""")));
        Assert.True(chat.GetProperty("succeeded").GetBoolean());
        var rec = chat.GetProperty("reconciliation");
        Assert.Equal("Tarjeta Estado", rec.GetProperty("accountName").GetString());
        Assert.Equal(2, rec.GetProperty("statementLines").GetInt32());
        Assert.Equal("NETFLIX.COM", rec.GetProperty("missing")[0].GetProperty("payee").GetString());
        Assert.Single(rec.GetProperty("payments").EnumerateArray());
        _ = card;

        Assert.Equal(HttpStatusCode.NoContent, (await c.DeleteAsync($"/api/v1/statements/{id}")).StatusCode);
        Assert.Equal("failed", (await Json(await c.PostAsync($"/api/v1/statements/{id}/unlock", Body("""{"password":"clave123"}""")))).GetProperty("state").GetString());
    }

    [RequiresDatabaseFact]
    public async Task Un_estado_demasiado_grande_se_rechaza_con_413_y_un_archivo_ilegible_se_reporta()
    {
        var c = Full();
        var big = new ByteArrayContent(new byte[FinanceChatLimits.MaxStatementBytes + 1]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await c.PostAsync("/api/v1/statements?name=grande.pdf", big)).StatusCode);

        var junk = await Json(await c.PostAsync("/api/v1/statements", new ByteArrayContent(Encoding.UTF8.GetBytes("no soy un pdf"))));
        Assert.Equal("failed", junk.GetProperty("state").GetString());
    }

    /// <summary>Un cuerpo sin Content-Length (chunked): el servidor lo corta al pasar del límite aunque no lo anuncie.</summary>
    private sealed class Unsized(byte[] data) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(data).AsTask();
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
    }

    [RequiresDatabaseFact]
    public async Task Un_estado_sin_longitud_anunciada_tambien_se_corta_al_pasar_del_limite()
    {
        var r = await Full().PostAsync("/api/v1/statements?name=grande.pdf", new Unsized(new byte[FinanceChatLimits.MaxStatementBytes + 10]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);

        var small = await Full().PostAsync("/api/v1/statements?name=estado.pdf", new Unsized(StatementTests.Plain));
        Assert.Equal("ready", (await Json(small)).GetProperty("state").GetString());
    }
}
