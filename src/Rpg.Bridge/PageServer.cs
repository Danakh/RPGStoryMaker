using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Bridge;

/// <summary>
/// The bridge for Soroto in the browser (<see cref="BridgePageProtocol"/>): a small HTTP API on this computer only
/// (<c>http://localhost:&lt;port&gt;</c>, <see cref="HttpListener"/>) that the web page calls with the key shown in the window.
/// Any site may call it (CORS answers its origin, and Chrome's private network preflight), but nothing is done without the
/// key; the listener only accepts the host name "localhost", which also stops DNS rebinding. Prompts are never shown nor kept.
/// </summary>
public sealed class PageServer(BridgeClient client) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The largest request accepted (a GM prompt with its schema weighs well under it).</summary>
    public const int MaxRequestBytes = 4 * 1024 * 1024;

    private HttpListener? _listener;
    private string _key = "";

    /// <summary>Listening: the address the page uses.</summary>
    public string? Url { get; private set; }

    /// <summary>Why it does not listen (port taken…), null when all is well.</summary>
    public LocalizedText? Error { get; private set; }

    /// <summary>Calls answered for the page.</summary>
    public int Calls { get; private set; }

    public event Action? Changed;

    /// <summary>A new key for the page (letters and digits, about 190 bits).</summary>
    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <summary>Listens on the port with the key (stopping first); false when the port cannot be taken.</summary>
    public bool Start(int port, string key)
    {
        Stop();
        _key = key;
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        try
        {
            listener.Start();
        }
        catch (Exception ex) when (ex is HttpListenerException or InvalidOperationException or PlatformNotSupportedException)
        {
            listener.Close();
            Error = new LocalizedText($"Le port {port} est déjà pris ou refusé ({ex.Message}) : choisissez-en un autre.",
                $"Port {port} is already taken or refused ({ex.Message}): choose another one.");
            Changed?.Invoke();
            return false;
        }
        _listener = listener;
        (Url, Error) = ($"http://localhost:{port}", null);
        Changed?.Invoke();
        _ = AcceptAsync(listener);
        return true;
    }

    public void Stop()
    {
        if (_listener is { } listener)
        {
            _listener = null;
            listener.Close();
        }
        Url = null;
        Changed?.Invoke();
    }

    public void Dispose() => Stop();

    private async Task AcceptAsync(HttpListener listener)
    {
        while (listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }
            _ = HandleAsync(context);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            if (request.Headers["Origin"] is { Length: > 0 } origin)
            {
                response.Headers["Access-Control-Allow-Origin"] = origin;
                response.Headers["Vary"] = "Origin";
            }
            if (request.HttpMethod == "OPTIONS")
            {
                response.Headers["Access-Control-Allow-Methods"] = "GET, POST";
                response.Headers["Access-Control-Allow-Headers"] = "Authorization, Content-Type";
                response.Headers["Access-Control-Allow-Private-Network"] = "true";
                response.Headers["Access-Control-Max-Age"] = "600";
                response.StatusCode = 204;
                return;
            }
            if (!Authorized(request.Headers["Authorization"]))
            {
                await WriteAsync(response, 401, new ErrorResponse("Bad key."));
                return;
            }
            switch (request.HttpMethod, request.Url?.AbsolutePath)
            {
                case ("GET", BridgePageProtocol.Modules):
                    await WriteAsync(response, 200, new BridgePageInfoDto(BridgeProtocol.Version, BridgeClient.ApplicationVersion, Environment.MachineName,
                        client.ModuleDtos()));
                    return;
                case ("POST", BridgePageProtocol.Complete or BridgePageProtocol.Stream):
                    if (request.ContentLength64 > MaxRequestBytes)
                    {
                        await WriteAsync(response, 413, new ErrorResponse("Request too large."));
                        return;
                    }
                    var call = await JsonSerializer.DeserializeAsync<BridgeCallDto>(request.InputStream, Json);
                    if (call is null)
                    {
                        await WriteAsync(response, 400, new ErrorResponse("Empty request."));
                        return;
                    }
                    Calls++;
                    Changed?.Invoke();
                    if (request.Url?.AbsolutePath == BridgePageProtocol.Stream)
                        await StreamAsync(response, call);
                    else
                        await WriteAsync(response, 200, await client.RunAsync(call));
                    return;
                default:
                    await WriteAsync(response, 404, new ErrorResponse("Unknown route."));
                    return;
            }
        }
        catch (JsonException)
        {
            await WriteAsync(response, 400, new ErrorResponse("Unreadable request."));
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException)
        {
            // The page went away.
        }
        finally
        {
            try
            {
                response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
            }
        }
    }

    private bool Authorized(string? header)
    {
        const string bearer = "Bearer ";
        if (_key.Length == 0 || header is null || !header.StartsWith(bearer, StringComparison.Ordinal))
            return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[bearer.Length..].Trim()), Encoding.UTF8.GetBytes(_key));
    }

    /// <summary>A streamed call: one JSON line per chunk, sent as soon as the module writes it, then the result.</summary>
    private async Task StreamAsync(HttpListenerResponse response, BridgeCallDto call)
    {
        response.StatusCode = 200;
        response.ContentType = BridgePageProtocol.NdJson + "; charset=utf-8";
        response.SendChunked = true;
        response.Headers["Cache-Control"] = "no-store";
        var result = await client.RunStreamedAsync(call, chunk => WriteLineAsync(response, new BridgePageStreamLineDto(Chunk: chunk)));
        await WriteLineAsync(response, new BridgePageStreamLineDto(Result: result));
    }

    private static readonly byte[] NewLine = [(byte)'\n'];

    private static async Task WriteLineAsync(HttpListenerResponse response, BridgePageStreamLineDto line)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(line, Json);
        await response.OutputStream.WriteAsync(bytes);
        await response.OutputStream.WriteAsync(NewLine);
        await response.OutputStream.FlushAsync();
    }

    private static async Task WriteAsync(HttpListenerResponse response, int status, object value)
    {
        response.StatusCode = status;
        response.ContentType = "application/json; charset=utf-8";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), Json);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
    }
}
