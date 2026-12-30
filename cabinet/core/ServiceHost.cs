using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MemoryBridge.Service;

public sealed class FrameTooLargeException : Exception { }

/// <summary>4-byte little-endian unsigned length prefix + UTF-8 JSON object. Single frame limit 1 MiB.</summary>
public static class PipeFraming
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static void WriteFrame(Stream stream, JsonObject payload)
    {
        var json = payload.ToJsonString(MetaJson.Options);
        var bytes = StrictUtf8.GetBytes(json);
        if (bytes.Length > Protocol.MaxFrameBytes)
            bytes = StrictUtf8.GetBytes(ServiceHost.InternalErrorJson());
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(len, (uint)bytes.Length);
        stream.Write(len);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush();
    }

    /// <summary>Returns null on clean EOF. Throws FrameTooLargeException, FormatException or IOException.</summary>
    public static JsonObject? ReadFrame(Stream stream)
    {
        var lenBuf = new byte[4];
        int read = ReadExact(stream, lenBuf, 4, allowEof: true);
        if (read == 0) return null;
        if (read < 4) return null;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(lenBuf);
        if (length == 0 || length > Protocol.MaxFrameBytes) throw new FrameTooLargeException();
        var buf = new byte[length];
        if (ReadExact(stream, buf, (int)length, allowEof: false) != length) return null;
        string text;
        try
        {
            text = StrictUtf8.GetString(buf);
        }
        catch (DecoderFallbackException)
        {
            throw new FormatException("invalid utf8");
        }
        try
        {
            var node = JsonNode.Parse(text);
            if (node is JsonObject obj) return obj;
            throw new FormatException("not an object");
        }
        catch (JsonException)
        {
            throw new FormatException("invalid json");
        }
    }

    private static int ReadExact(Stream stream, byte[] buffer, int count, bool allowEof)
    {
        int offset = 0;
        while (offset < count)
        {
            int n;
            try
            {
                n = stream.Read(buffer, offset, count - offset);
            }
            catch (IOException)
            {
                if (allowEof && offset == 0) return 0;
                throw;
            }
            if (n == 0)
            {
                if (allowEof && offset == 0) return 0;
                return offset;
            }
            offset += n;
        }
        return offset;
    }
}

/// <summary>Single-instance named-pipe host. Enforces first-frame authentication, role binding and process identity.</summary>
public sealed class ServiceHost : IDisposable
{
    private readonly MemoryService _service;
    private readonly string _pipeName;
    private readonly object _activeLock = new();
    private readonly List<ConnectionContext> _activeContexts = new();
    private readonly List<Stream> _openStreams = new();
    private readonly List<Task> _connectionTasks = new();
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private NamedPipeServerStream? _waitingPipe;
    private TaskCompletionSource<bool> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _disposed;

    public MemoryService Service => _service;
    public string PipeName => _pipeName;

    public ServiceHost(ServiceOptions options)
    {
        _service = new MemoryService(options);
        _pipeName = ProfileResolver.PipeName(options.Profile);
        _service.IsPairingConnectionAlive = id =>
        {
            lock (_activeLock)
            {
                return _activeContexts.Any(c => c.PairingId == id && c.Role == ConnectionRole.PairingPending && !c.Closed && c.VerifyLaunch?.Invoke() == true);
            }
        };
    }

    public static string InternalErrorJson() => "{\"v\":1,\"code\":\"INTERNAL_ERROR\",\"data\":{}}";

    public Task<bool> WaitUntilReadyAsync(TimeSpan timeout)
    {
        return _ready.Task.WaitAsync(timeout);
    }

    public void Start()
    {
        if (_cts is not null) throw new InvalidOperationException("already started");
        _cts = new CancellationTokenSource();
        _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                lock (_activeLock) _waitingPipe = server;
                _ready.TrySetResult(true);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                lock (_activeLock) _waitingPipe = null;
                var peer = ProcessIdentity.ResolveClientInfo(server.SafePipeHandle.DangerousGetHandle());
                if (peer is null)
                {
                    server.Dispose();
                    continue;
                }
                var ctx = new ConnectionContext();
                var task = Task.Run(() => HandleConnectionAsync(server, peer, ctx, ct), CancellationToken.None);
                lock (_activeLock)
                {
                    _openStreams.Add(server);
                    _connectionTasks.Add(task);
                }
            }
            catch (OperationCanceledException)
            {
                server?.Dispose();
                break;
            }
            catch (Exception)
            {
                server?.Dispose();
                if (ct.IsCancellationRequested) break;
                try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private async Task HandleConnectionAsync(NamedPipeServerStream server, PeerProcessInfo peer, ConnectionContext ctx, CancellationToken ct)
    {
        lock (_activeLock) _activeContexts.Add(ctx);
        try
        {
            while (!ct.IsCancellationRequested && !ctx.Closed)
            {
                JsonObject? frame;
                try
                {
                    frame = PipeFraming.ReadFrame(server);
                }
                catch (FrameTooLargeException)
                {
                    break;
                }
                catch (FormatException)
                {
                    PipeFraming.WriteFrame(server, MemoryService.Error("", ResultCodes.InvalidParams));
                    continue;
                }
                catch (IOException)
                {
                    break;
                }
                if (frame is null) break;

                if (ctx.Role == ConnectionRole.Unauthenticated)
                {
                    if (frame.ContainsKey("auth"))
                    {
                        var (authResp, code) = Authenticate(frame, peer, ctx);
                        PipeFraming.WriteFrame(server, authResp);
                        if (code != ResultCodes.Authenticated) break;
                        continue;
                    }
                    if (TryReadRequest(frame, out var prid, out var pmethod, out var pparams, out var perr) && perr is null &&
                        pmethod == "pairing.begin")
                    {
                        JsonObject resp;
                        try
                        {
                            resp = _service.BeginPairing(ctx, prid, pparams!, peer);
                        }
                        catch (Exception)
                        {
                            resp = MemoryService.Error(prid, ResultCodes.InternalError);
                        }
                        PipeFraming.WriteFrame(server, resp);
                        continue;
                    }
                    PipeFraming.WriteFrame(server, new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.AuthFailed });
                    break;
                }

                if (frame.ContainsKey("auth"))
                {
                    PipeFraming.WriteFrame(server, MemoryService.Error("", ResultCodes.InvalidParams));
                    continue;
                }
                if (!TryReadRequest(frame, out var rid, out var method, out var parameters, out var err))
                {
                    PipeFraming.WriteFrame(server, MemoryService.Error(rid, err!));
                    continue;
                }
                if (ctx.Role == ConnectionRole.PairingPending && method != "pairing.status")
                {
                    PipeFraming.WriteFrame(server, new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.AuthFailed });
                    break;
                }
                if (ctx.Role is ConnectionRole.Adapter or ConnectionRole.PairingPending &&
                    ctx.VerifyLaunch?.Invoke() != true)
                {
                    PipeFraming.WriteFrame(server, MemoryService.Error(rid, ResultCodes.AuthFailed));
                    break;
                }
                var response = _service.HandleRequest(ctx, rid, method, parameters!);
                PipeFraming.WriteFrame(server, response);
                if (method == "pairing.status" && response["code"]?.GetValue<string>() == ResultCodes.PairingApproved)
                    break;
            }
        }
        catch (IOException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _service.OnDisconnected(ctx);
            lock (_activeLock)
            {
                _activeContexts.Remove(ctx);
                _openStreams.Remove(server);
            }
            try { server.Dispose(); } catch { }
        }
        await Task.CompletedTask;
    }

    private static bool TryReadRequest(JsonObject frame, out string requestId, out string method, out JsonObject? parameters, out string? error)
    {
        requestId = "";
        method = "";
        parameters = null;
        error = null;
        // version first
        if (!frame.ContainsKey("v") || frame["v"] is not JsonValue vv || !vv.TryGetValue<int>(out var version))
        {
            error = ResultCodes.InvalidParams;
            return false;
        }
        if (frame.ContainsKey("request_id") && frame["request_id"] is JsonValue rv && rv.TryGetValue<string>(out var ridRaw) &&
            FieldRules.IsValidRequestId(ridRaw))
            requestId = ridRaw!;
        if (version != Protocol.Version)
        {
            error = ResultCodes.UnsupportedVersion;
            return false;
        }
        foreach (var kv in frame)
        {
            if (kv.Key is not ("v" or "request_id" or "method" or "params"))
            {
                error = ResultCodes.InvalidParams;
                return false;
            }
        }
        if (requestId.Length == 0)
        {
            error = ResultCodes.InvalidParams;
            return false;
        }
        if (!frame.ContainsKey("method") || frame["method"] is not JsonValue mv || !mv.TryGetValue<string>(out var m) ||
            m is null || m.Length > 64 || !IsMethodName(m))
        {
            error = ResultCodes.InvalidParams;
            return false;
        }
        if (!frame.ContainsKey("params") || frame["params"] is not JsonObject po)
        {
            error = ResultCodes.InvalidParams;
            return false;
        }
        method = m;
        parameters = po;
        return true;
    }

    private static bool IsMethodName(string m)
    {
        foreach (var c in m)
        {
            if (!((c >= 'a' && c <= 'z') || c == '.' || c == '_')) return false;
        }
        return m.Contains('.');
    }

    private (JsonObject response, string code) Authenticate(JsonObject frame, PeerProcessInfo peer, ConnectionContext ctx)
    {
        JsonObject Fail() => new() { ["v"] = Protocol.Version, ["code"] = ResultCodes.AuthFailed };
        foreach (var kv in frame)
        {
            if (kv.Key is not ("v" or "auth")) return (new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.InvalidParams }, ResultCodes.InvalidParams);
        }
        if (frame["v"] is not JsonValue vv || !vv.TryGetValue<int>(out var version)) return (Fail(), ResultCodes.AuthFailed);
        if (version != Protocol.Version) return (new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.UnsupportedVersion }, ResultCodes.UnsupportedVersion);
        if (frame["auth"] is not JsonObject auth) return (Fail(), ResultCodes.AuthFailed);
        foreach (var kv in auth)
        {
            if (kv.Key is not ("principal" or "token")) return (Fail(), ResultCodes.AuthFailed);
        }
        if (auth["principal"] is not JsonValue pv || !pv.TryGetValue<string>(out var principal) || principal is null) return (Fail(), ResultCodes.AuthFailed);
        if (auth["token"] is not JsonValue tv || !tv.TryGetValue<string>(out var token) || token is null) return (Fail(), ResultCodes.AuthFailed);
        if (!FieldRules.TokenRegex.IsMatch(token)) return (Fail(), ResultCodes.AuthFailed);

        bool peerMatches(string exePath, string exeSha)
        {
            return !string.IsNullOrEmpty(peer.ExePath) && !string.IsNullOrEmpty(peer.ExeSha256) &&
                   string.Equals(peer.ExePath, exePath, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(peer.ExeSha256, exeSha, StringComparison.OrdinalIgnoreCase);
        }

        bool TokenMatches(string salt, string expectedHash)
        {
            var actual = Hashing.Sha256Hex(salt + "|" + token);
            return System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(actual), Encoding.UTF8.GetBytes(expectedHash));
        }

        if (principal == "desktop")
        {
            var owner = _service.Policy.GetOwner();
            if (owner is null || !peerMatches(owner.ExePath, owner.ExeSha256) || !TokenMatches(owner.TokenSalt, owner.TokenHash))
                return (Fail(), ResultCodes.AuthFailed);
            ctx.Role = ConnectionRole.Desktop;
            ctx.ClientId = null;
            return (new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.Authenticated }, ResultCodes.Authenticated);
        }
        if (!FieldRules.IsValidTokenId(principal)) return (Fail(), ResultCodes.AuthFailed);
        var client = _service.Policy.GetClient(principal);
        if (client is null || !peerMatches(client.ExePath, client.ExeSha256) ||
            !peer.ValidLaunch(client.Instance, _service.Options.AllowInProcessTestAdapter) ||
            !string.Equals(client.ParentExe, peer.ParentExe, StringComparison.OrdinalIgnoreCase) ||
            client.ParentSha256 != peer.ParentSha256 || !peer.StillRunning() ||
            !TokenMatches(client.TokenSalt, client.TokenHash))
            return (Fail(), ResultCodes.AuthFailed);
        ctx.VerifyLaunch = peer.StillRunning;
        ctx.Role = ConnectionRole.Adapter;
        ctx.ClientId = client.ClientId;
        return (new JsonObject { ["v"] = Protocol.Version, ["code"] = ResultCodes.Authenticated }, ResultCodes.Authenticated);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts?.Cancel(); } catch { }
        lock (_activeLock)
        {
            try { _waitingPipe?.Dispose(); } catch { }
            foreach (var s in _openStreams.ToList())
            {
                try { s.Dispose(); } catch { }
            }
        }
        try { _acceptTask?.Wait(2000); } catch { }
        Task[] tasks;
        lock (_activeLock) tasks = _connectionTasks.ToArray();
        try { Task.WaitAll(tasks, 2000); } catch { }
        _cts?.Dispose();
        _service.Dispose();
    }
}
