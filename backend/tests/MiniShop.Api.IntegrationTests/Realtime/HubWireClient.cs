using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using MiniShop.Api.Realtime;

namespace MiniShop.Api.IntegrationTests.Realtime;

/// <summary>
/// Client SignalR tối giản nói thẳng giao thức JSON trên WebSocket của TestServer (package
/// <c>Microsoft.AspNetCore.SignalR.Client</c> không nằm trong bảng approved). Đủ cho test: negotiate → WebSocket với
/// <c>?access_token=</c> như client JS → handshake → đọc message (mỗi message kết thúc bằng ký tự 0x1E).
/// </summary>
internal sealed class HubWireClient : IAsyncDisposable
{
    private const char _recordSeparator = '\u001e';

    private readonly WebSocket _socket;
    private readonly StringBuilder _pending = new();

    private HubWireClient(WebSocket socket) => _socket = socket;

    /// <summary>Completion của lời gọi thử trong <see cref="ConnectAsync"/> (hub không có method cho client gọi).</summary>
    public JsonElement ProbeCompletion { get; private set; }

    /// <summary>POST negotiate với header Bearer (giống client JS), trả về connectionToken.</summary>
    public static async Task<string> NegotiateAsync(HttpClient http, string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{OrderHub.Path}/negotiate?negotiateVersion=1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return body.RootElement.GetProperty("connectionToken").GetString()!;
    }

    /// <summary>
    /// Negotiate + mở WebSocket (token CHỈ ở query, như trình duyệt) + handshake. Sau đó gọi một method không tồn tại
    /// và chờ completion: server chỉ xử lý message của client SAU khi đã đăng ký kết nối (OnConnected), nên khi hàm này
    /// trả về, <c>Clients.User(...)</c> chắc chắn thấy kết nối — test không phải chờ mò.
    /// </summary>
    public static async Task<HubWireClient> ConnectAsync(TestServer server, string accessToken, CancellationToken ct)
    {
        using var http = server.CreateClient();
        var connectionToken = await NegotiateAsync(http, accessToken, ct);

        var uri = new Uri(
            $"ws://localhost{OrderHub.Path}?id={Uri.EscapeDataString(connectionToken)}"
            + $"&{RealtimeExtensions.AccessTokenQueryKey}={Uri.EscapeDataString(accessToken)}");
        var socket = await server.CreateWebSocketClient().ConnectAsync(uri, ct);
        var client = new HubWireClient(socket);

        await client.SendAsync("""{"protocol":"json","version":1}""", ct);
        var handshake = await client.ReceiveAsync(ct);
        handshake.TryGetProperty("error", out _).ShouldBeFalse($"Handshake lỗi: {handshake}");

        await client.SendAsync("""{"type":1,"invocationId":"probe","target":"NoSuchMethod","arguments":[]}""", ct);
        client.ProbeCompletion = await client.ReceiveAsync(m => m.GetProperty("type").GetInt32() == 3, ct);
        return client;
    }

    /// <summary>Message invocation (type 1) kế tiếp, bỏ qua ping (type 6).</summary>
    public Task<JsonElement> ReceiveInvocationAsync(CancellationToken ct) =>
        ReceiveAsync(m => m.GetProperty("type").GetInt32() == 1, ct);

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }

        _socket.Dispose();
    }

    private Task SendAsync(string json, CancellationToken ct) =>
        _socket.SendAsync(Encoding.UTF8.GetBytes(json + _recordSeparator), WebSocketMessageType.Text, true, ct);

    private async Task<JsonElement> ReceiveAsync(Func<JsonElement, bool> match, CancellationToken ct)
    {
        while (true)
        {
            var message = await ReceiveAsync(ct);
            if (match(message))
            {
                return message;
            }
        }
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (true)
        {
            var text = _pending.ToString();
            var end = text.IndexOf(_recordSeparator, StringComparison.Ordinal);
            if (end >= 0)
            {
                _pending.Remove(0, end + 1);
                using var document = JsonDocument.Parse(text[..end]);
                return document.RootElement.Clone();
            }

            var result = await _socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException($"Server đóng kết nối: {result.CloseStatus} {result.CloseStatusDescription}");
            }

            _pending.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
        }
    }
}
