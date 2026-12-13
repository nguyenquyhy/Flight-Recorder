using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace FlightRecorder.Client.Remote;

public record PanelCommand(string Action, double? Value, string? Name, bool Confirm);

/// <summary>
/// The HTTP server the in-simulator panel talks to. It only listens on this PC. The same panel is
/// also served at http://127.0.0.1:39127/ to try it in a desktop browser.
/// </summary>
public sealed class PanelServer : IDisposable
{
    public const int Port = 39127;
    private const string MarkerHeader = "X-FlightRecorder";
    private const int MaximumBodyBytes = 4096;

    private static readonly JsonSerializerOptions jsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly Dictionary<string, (string file, string contentType)> pages = new()
    {
        ["/"] = ("standalone.html", "text/html; charset=utf-8"),
        ["/panel.js"] = ("panel.js", "text/javascript; charset=utf-8"),
        ["/panel.css"] = ("panel.css", "text/css; charset=utf-8"),
    };

    private readonly ILogger logger;
    private readonly Func<Task<object>> getState;
    private readonly Func<Task<object>> getFiles;
    private readonly Func<PanelCommand, Task<object>> execute;
    private HttpListener? listener;

    public PanelServer(ILogger logger, Func<Task<object>> getState, Func<Task<object>> getFiles, Func<PanelCommand, Task<object>> execute)
    {
        this.logger = logger;
        this.getState = getState;
        this.getFiles = getFiles;
        this.execute = execute;
    }

    public void Start()
    {
        var newListener = new HttpListener();
        newListener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        try
        {
            newListener.Start();
        }
        catch (HttpListenerException ex)
        {
            // A busy port must not stop the recorder: the panel is optional.
            logger.LogWarning(ex, "Cannot listen on port {port}; the in-simulator panel will not be available.", Port);
            newListener.Close();
            return;
        }

        listener = newListener;
        _ = Task.Run(() => AcceptAsync(newListener));
    }

    public void Dispose()
    {
        listener?.Close();
        listener = null;
    }

    private async Task AcceptAsync(HttpListener active)
    {
        while (active.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await active.GetContextAsync();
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
            var path = request.Url?.AbsolutePath ?? "/";

            // The Host check stops a web site that resolves its own name to 127.0.0.1 (DNS
            // rebinding); the Origin check stops the other web pages of the pilot's browser.
            var origin = request.Headers["Origin"];
            if (request.Url?.Host is not ("127.0.0.1" or "localhost") || !IsTrustedOrigin(origin))
            {
                logger.LogWarning("Refused a {path} request from origin {origin}.", path, origin ?? "(none)");
                response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            response.Headers["Cache-Control"] = "no-store";
            if (origin != null)
            {
                response.Headers["Access-Control-Allow-Origin"] = origin;
            }

            if (request.HttpMethod == "OPTIONS")
            {
                response.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS";
                response.Headers["Access-Control-Allow-Headers"] = MarkerHeader + ", Content-Type";
                response.StatusCode = (int)HttpStatusCode.NoContent;
                return;
            }

            if (request.HttpMethod == "GET" && pages.TryGetValue(path, out var page))
            {
                var file = Path.Combine(AppContext.BaseDirectory, "panel", page.file);
                await WriteAsync(response, await File.ReadAllBytesAsync(file), page.contentType);
                return;
            }

            // A custom header cannot be sent to another origin without the preflight above.
            if (request.Headers[MarkerHeader] != "1")
            {
                response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            object? result = (request.HttpMethod, path) switch
            {
                ("GET", "/api/state") => await getState(),
                ("GET", "/api/files") => await getFiles(),
                ("POST", "/api/command") => await ExecuteAsync(request),
                _ => null
            };

            if (result == null)
            {
                response.StatusCode = (int)HttpStatusCode.NotFound;
                return;
            }

            await WriteAsync(response, JsonSerializer.SerializeToUtf8Bytes(result, jsonOptions), "application/json; charset=utf-8");
        }
        catch (JsonException)
        {
            response.StatusCode = (int)HttpStatusCode.BadRequest;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Panel request failed.");
            response.StatusCode = (int)HttpStatusCode.InternalServerError;
        }
        finally
        {
            try
            {
                response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                // The panel went away.
            }
        }
    }

    private async Task<object?> ExecuteAsync(HttpListenerRequest request)
    {
        if (request.ContentLength64 is < 0 or > MaximumBodyBytes) return null;

        using var reader = new StreamReader(request.InputStream, Encoding.UTF8);
        var command = JsonSerializer.Deserialize<PanelCommand>(await reader.ReadToEndAsync(), jsonOptions);
        return command?.Action == null ? null : await execute(command);
    }

    private static async Task WriteAsync(HttpListenerResponse response, byte[] content, string contentType)
    {
        response.ContentType = contentType;
        response.ContentLength64 = content.Length;
        await response.OutputStream.WriteAsync(content);
    }

    // The simulator's own pages have a coui:// or opaque origin; a web page has an http one.
    private static bool IsTrustedOrigin(string? origin)
    {
        if (string.IsNullOrEmpty(origin)) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri))
        {
            return !origin.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        }
        return uri.Scheme is not ("http" or "https") || uri.Host is "127.0.0.1" or "localhost";
    }
}
