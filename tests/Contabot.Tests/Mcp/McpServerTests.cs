using System.Text.Json;
using System.Text.Json.Nodes;
using Contabot.Domain.Security;
using Contabot.Web.Api.Mcp;

namespace Contabot.Tests.Mcp;

public sealed class McpServerTests
{
    private static readonly IReadOnlySet<ApiScope> Reader = new HashSet<ApiScope> { ApiScope.AccountsRead };
    private static readonly IReadOnlySet<ApiScope> Writer = new HashSet<ApiScope> { ApiScope.AccountsRead, ApiScope.TransactionsWrite };

    private static McpServer Server(Func<JsonElement, Task<McpToolResult>>? run = null) => new(
    [
        new McpTool("leer", "Lee.", ApiScope.AccountsRead, new JsonObject { ["type"] = "object" }, (a, _) => (run ?? (_ => Task.FromResult(new McpToolResult("ok"))))(a)),
        new McpTool("escribir", "Escribe.", ApiScope.TransactionsWrite, new JsonObject { ["type"] = "object" }, (_, _) => Task.FromResult(new McpToolResult("hecho")), ReadOnly: false),
    ], "1.2.3");

    private static async Task<JsonElement> Ask(McpServer server, string json, IReadOnlySet<ApiScope>? scopes = null) =>
        JsonElement.Parse((await server.HandleAsync(json, scopes ?? Writer, CancellationToken.None))!);

    [Fact]
    public async Task Initialize_responde_con_la_version_pedida_si_se_conoce_y_con_la_ultima_si_no()
    {
        var known = await Ask(Server(), """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}""");
        Assert.Equal("2024-11-05", known.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("contabot", known.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.Equal("1.2.3", known.GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());

        var unknown = await Ask(Server(), """{"jsonrpc":"2.0","id":"a","method":"initialize","params":{"protocolVersion":"1999-01-01"}}""");
        Assert.Equal(McpServer.LatestProtocol, unknown.GetProperty("result").GetProperty("protocolVersion").GetString());
        Assert.Equal("a", unknown.GetProperty("id").GetString());

        var none = await Ask(Server(), """{"jsonrpc":"2.0","id":2,"method":"initialize"}""");
        Assert.Equal(McpServer.LatestProtocol, none.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public async Task Una_notificacion_no_recibe_respuesta_y_ping_responde_vacio()
    {
        Assert.Null(await Server().HandleAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", Writer, CancellationToken.None));
        var ping = await Ask(Server(), """{"jsonrpc":"2.0","id":7,"method":"ping"}""");
        Assert.Equal(JsonValueKind.Object, ping.GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task Solo_se_listan_las_herramientas_que_el_token_permite()
    {
        var all = await Ask(Server(), """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.Equal(["leer", "escribir"], all.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToArray());
        var write = all.GetProperty("result").GetProperty("tools")[1];
        Assert.False(write.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

        var read = await Ask(Server(), """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Reader);
        Assert.Equal(["leer"], read.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToArray());
    }

    [Fact]
    public async Task Llamar_a_una_herramienta_devuelve_su_texto()
    {
        var reply = await Ask(Server(a => Task.FromResult(new McpToolResult($"hola {a.GetProperty("quien").GetString()}"))),
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"leer","arguments":{"quien":"Ana"}}}""");
        var result = reply.GetProperty("result");
        Assert.Equal("hola Ana", result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.False(result.GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task Sin_argumentos_la_herramienta_recibe_un_objeto_vacio()
    {
        var reply = await Ask(Server(a => Task.FromResult(new McpToolResult(a.ValueKind.ToString()))),
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"leer"}}""");
        Assert.Equal("Object", reply.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Un_fallo_de_la_herramienta_o_un_argumento_roto_se_devuelve_como_error_legible()
    {
        var failed = await Ask(Server(_ => Task.FromResult(new McpToolResult("no se pudo", IsError: true))),
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"leer"}}""");
        Assert.True(failed.GetProperty("result").GetProperty("isError").GetBoolean());

        var broken = await Ask(Server(a => Task.FromResult(new McpToolResult(a.GetProperty("falta").GetString()!))),
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"leer"}}""");
        Assert.True(broken.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("Argumentos no válidos", broken.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Una_herramienta_sin_permiso_se_ve_como_inexistente()
    {
        var denied = await Ask(Server(), """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"escribir"}}""", Reader);
        Assert.Equal(-32602, denied.GetProperty("error").GetProperty("code").GetInt32());

        var unknown = await Ask(Server(), """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"nada"}}""");
        Assert.Equal(-32602, unknown.GetProperty("error").GetProperty("code").GetInt32());

        var noName = await Ask(Server(), """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{}}""");
        Assert.Equal(-32602, noName.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory]
    [InlineData("no es json", -32700)]
    [InlineData("[1,2]", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"resources/list"}""", -32601)]
    public async Task Los_mensajes_incorrectos_responden_con_el_codigo_de_error_de_json_rpc(string body, int code)
    {
        var reply = await Ask(Server(), body);
        Assert.Equal(code, reply.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task La_cancelacion_se_propaga()
    {
        var server = Server(_ => throw new OperationCanceledException());
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            server.HandleAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"leer"}}""", Writer, CancellationToken.None));
    }
}
