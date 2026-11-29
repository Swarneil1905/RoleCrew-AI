using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RoleCrew.Protocol;

namespace RoleCrew.Host;

public sealed class PipeRpcServer(string pipeName, string launchToken, RpcServerStub handler,
    Func<string, long, CancellationToken, IAsyncEnumerable<WireEvent>> readEvents, Func<string, long> lastSequence)
{
    public async Task RunAsync(CancellationToken ct, Action? ready = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Windows named pipes are required.");
        bool first = true;
        while (!ct.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            if (first) { first = false; ready?.Invoke(); }
            await pipe.WaitForConnectionAsync(ct);
            try { await ServeAsync(pipe, ct); }
            catch (Exception e) when (e is IOException or JsonException or OperationCanceledException) { }
        }
    }

    private async Task ServeAsync(Stream pipe, CancellationToken stop)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var ct = connection.Token;
        using var gate = new SemaphoreSlim(1);
        var requests = new ConcurrentDictionary<string, CancellationTokenSource>();
        var subscriptions = new Dictionary<string, (string Run, CancellationTokenSource Source, Task Pump)>();
        var tasks = new List<Task>();
        bool authenticated = false;
        bool legacy = false;
        Task Write(object value) => PipeFraming.WriteAsync(pipe, value, gate, ct);
        Task Success(string id, object result) => Write(new { jsonrpc = "2.0", id, result });
        Task Failure(string? id, int code, string message) => Write(new { jsonrpc = "2.0", id, error = new { code, message } });
        async Task Dispatch(RpcRequest request, CancellationTokenSource cancellation)
        {
            try
            {
                var result = await handler.DispatchAsync(request, cancellation.Token);
                await Success(request.Id, legacy ? LegacyPeer.Result(result) : result);
            }
            catch (OperationCanceledException) { await Failure(request.Id, -32800, "Request cancelled."); }
            catch (RoleCrew.Engine.LibraryConflictException conflict) { await Failure(request.Id, -32009, conflict.Message); }
            catch (NotSupportedException) { await Failure(request.Id, -32601, "Method not implemented."); }
            catch (Exception) { await Failure(request.Id, -32603, "Request failed."); }
            finally { requests.TryRemove(request.Id, out _); cancellation.Dispose(); }
        }
        async Task Pump(string run, long after, CancellationToken token)
        {
            try
            {
                await foreach (var item in readEvents(run, after, token).WithCancellation(token))
                {
                    if (item.RunId != run || item.Seq != after + 1) throw new IOException("Noncontiguous event stream.");
                    var batch = new EventsBatch { Jsonrpc = "2.0", Method = "events.batch",
                        Params = new EventBatchParams { RunId = run, Events = new[] { item } } };
                    ProtocolWire.ReadBatch(JsonSerializer.SerializeToElement(batch, ProtocolWire.Options));
                    // Once the header starts, finish this frame even if its subscription is cancelled.
                    await PipeFraming.WriteAsync(pipe, legacy && item is RunCreatedEvent ? LegacyPeer.CreationBatch(batch) : batch, gate, ct, token);
                    after = item.Seq;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch { connection.Cancel(); pipe.Close(); }
        }
        try
        {
            while (await PipeFraming.ReadAsync(pipe, ct) is { } json)
            {
                RpcRequest request;
                string? id = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("id", out var rawId) && rawId.ValueKind == JsonValueKind.String ? rawId.GetString() : null;
                try { request = ProtocolWire.ReadRequest(json); }
                catch (Exception e) when (e is JsonException or ArgumentException or NotSupportedException)
                { await Failure(id, -32600, "Invalid request or incompatible protocol."); if (!authenticated) return; continue; }
                if (!authenticated)
                {
                    if (request is not SystemHelloRequest hello || !CryptographicOperations.FixedTimeEquals(
                        SHA256.HashData(Encoding.UTF8.GetBytes(hello.Params.LaunchToken)), SHA256.HashData(Encoding.UTF8.GetBytes(launchToken))))
                    { await Failure(id, -32001, "Authentication required."); return; }
                    legacy = ProtocolWire.UsesLegacySummaries(hello.Params.ClientVersion);
                    authenticated = true;
                    await Success(request.Id, new HelloResult {
                        ProtocolVersion = legacy ? $"1.{hello.Params.ClientVersion.Split('.')[1]}.0" : ProtocolVersion.Current,
                        Capabilities = legacy ? ["events.resume", "rpc.cancel"] : ["events.resume", "rpc.cancel", "runs.summary.v2", "approvals.inbox"]
                    });
                    continue;
                }
                switch (request)
                {
                    case SystemHelloRequest: await Failure(id, -32600, "Already authenticated."); break;
                    case SystemPingRequest: await Success(request.Id, new Empty()); break;
                    case RpcCancelRequest cancel:
                        if (requests.TryGetValue(cancel.Params.RequestId, out var pending))
                        {
                            try { await pending.CancelAsync(); }
                            catch (ObjectDisposedException) { /* The request completed concurrently. */ }
                        }
                        await Success(request.Id, new Empty()); break;
                    case EventsSubscribeRequest subscribe:
                        if (string.IsNullOrWhiteSpace(subscribe.Params.RunId)) { await Failure(id, -32602, "A runId is required for a sequence cursor."); break; }
                        if (subscriptions.Count >= 32 || subscriptions.Values.Any(s => s.Run == subscribe.Params.RunId))
                        { await Failure(id, -32602, "Subscription limit or duplicate run subscription."); break; }
                        if (subscribe.Params.AfterSeq > lastSequence(subscribe.Params.RunId))
                        { await Failure(id, -32602, "Cursor is ahead of the committed history."); break; }
                        var key = Guid.NewGuid().ToString("N");
                        var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        await Success(request.Id, new Subscription { SubscriptionId = key });
                        var pump = Pump(subscribe.Params.RunId, subscribe.Params.AfterSeq, source.Token);
                        subscriptions.Add(key, (subscribe.Params.RunId, source, pump));
                        tasks.Add(pump);
                        break;
                    case EventsUnsubscribeRequest unsubscribe:
                        if (subscriptions.Remove(unsubscribe.Params.SubscriptionId, out var sub)) { await sub.Source.CancelAsync(); await sub.Pump; sub.Source.Dispose(); }
                        await Success(request.Id, new Empty()); break;
                    default:
                        if (requests.Count >= 128) { await Failure(id, -32000, "Too many outstanding requests."); break; }
                        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        if (!requests.TryAdd(request.Id, cancellation)) { cancellation.Dispose(); await Failure(id, -32600, "Duplicate request ID."); break; }
                        tasks.Add(Dispatch(request, cancellation));
                        tasks.RemoveAll(task => task.IsCompletedSuccessfully);
                        break;
                }
            }
        }
        finally
        {
            await connection.CancelAsync();
            try { await Task.WhenAll(tasks); } catch (Exception e) when (e is IOException or OperationCanceledException) { }
            foreach (var sub in subscriptions.Values) sub.Source.Dispose();
        }
    }
}
