using System;
using System.ComponentModel;
using System.IO;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Small response returned by the session-scoped permission server.</summary>
internal sealed record LockScreenCachePermissionResponse(int ExitCode, string? Error);

/// <summary>Starts or reuses one elevated permission server per interactive user session.</summary>
internal static class LockScreenCachePermissionClient
{
    private static readonly object Sync = new();
    private static bool _hasGranted;
    private static Process? _serverProcess;

    /// <summary>True once this process has an approved, reachable helper.</summary>
    internal static bool HasGranted => _hasGranted;

    /// <summary>Starts or reuses the approved server without requiring the cache to exist yet.</summary>
    internal static void PrepareServer()
    {
        lock (Sync)
        {
            try
            {
                PingServer(allowElevation: true);
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                // A cached server may have exited between connections; start or reuse one more time.
                AppLogger.Write("lock-screen.permission-ping-retry", ex);
                PingServer(allowElevation: true);
            }
            _hasGranted = true;
        }
    }

    /// <summary>Checks an already approved helper without asking for elevation again.</summary>
    /// <returns><c>true</c> when the existing helper answered.</returns>
    internal static bool TryPingApprovedServer()
    {
        lock (Sync)
        {
            try
            {
                PingServer(allowElevation: false);
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                AppLogger.Write("lock-screen.permission-ping", ex);
                return false;
            }
        }
    }

    /// <summary>Verifies that the session helper is alive and accepting requests.</summary>
    private static void PingServer(bool allowElevation)
    {
        using NamedPipeClientStream client = ConnectServer(allowElevation);
        ExchangePing(client);
    }

    /// <summary>Sends one health-check request over an already connected client pipe.</summary>
    internal static void ExchangePing(NamedPipeClientStream client)
    {
        using var writer = new StreamWriter(client, new UTF8Encoding(false), bufferSize: 128, leaveOpen: true)
        {
            AutoFlush = true
        };
        writer.WriteLine("ping");
        using var reader = new StreamReader(client, Encoding.UTF8, false, 128, leaveOpen: true);
        string? line = reader.ReadLine();
        if (line is null || line.Length > 4096)
            throw new IOException("The cache-permission server returned an invalid response.");
        LockScreenCachePermissionResponse? response;
        try
        {
            response = JsonSerializer.Deserialize<LockScreenCachePermissionResponse>(line);
        }
        catch (JsonException ex)
        {
            throw new IOException("The cache-permission server returned malformed data.", ex);
        }
        if (response is null || response.ExitCode != 0)
            throw new IOException("The cache-permission server is not ready.");
    }

    /// <summary>Reuses the running server or approves it once, then requests a bounded ACL grant.</summary>
    internal static void GrantAccess(bool allowElevation = true)
    {
        lock (Sync)
        {
            try
            {
                using NamedPipeClientStream client = ConnectServer(allowElevation: allowElevation && !_hasGranted);
                using var writer = new StreamWriter(client, new UTF8Encoding(false), bufferSize: 128, leaveOpen: true)
                {
                    AutoFlush = true
                };
                writer.WriteLine("grant");
                using var reader = new StreamReader(client, Encoding.UTF8, false, 128, leaveOpen: true);
                string? line = reader.ReadLine();
                if (line is null || line.Length > 4096)
                    throw new IOException("The cache-permission server returned an invalid response.");
                LockScreenCachePermissionResponse? response = JsonSerializer.Deserialize<LockScreenCachePermissionResponse>(line);
                if (response is null || response.ExitCode != 0)
                    throw new UnauthorizedAccessException(
                        "Windows could not grant access to the current user's lock-screen cache. " +
                        "Administrator approval and write permission are required; ownership is not changed.");
            }
            catch (TimeoutException ex)
            {
                throw new IOException("The cache-permission server timed out.", ex);
            }
            catch (JsonException ex)
            {
                throw new IOException("The cache-permission server returned malformed data.", ex);
            }
            _hasGranted = true;
        }
    }

    /// <summary>Connects to the existing server or starts it once after UAC approval.</summary>
    /// <param name="allowElevation">When false, only an already running helper is used.</param>
    private static NamedPipeClientStream ConnectServer(bool allowElevation)
    {
        string sid;
        using (var identity = WindowsIdentity.GetCurrent())
            sid = identity.User?.Value ?? throw new InvalidOperationException("The current user's SID is unavailable.");
        string pipeName = "AyoJamaah.LockScreen." + sid;
        // A healthy helper is idle between requests. Wait briefly before asking for
        // elevation so a refresh never opens a second consent prompt.
        if (TryConnect(pipeName, TimeSpan.FromSeconds(1), out NamedPipeClientStream? existing))
            return existing!;
        if (!allowElevation)
            throw new IOException("The approved cache-permission helper is not running.");
        StartServer(sid);
        // Use a synchronous client for the bounded request/response exchange.
        // PipeStream does not support ReadTimeout/WriteTimeout, so the helper must
        // always answer or disconnect instead of relying on stream timeout setters.
        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
        ConnectWithRetry(client);
        return client;
    }

    /// <summary>Retries a pipe connection for a short period before deciding no helper is listening.</summary>
    private static bool TryConnect(string pipeName, TimeSpan timeout, out NamedPipeClientStream? connected)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            var candidate = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
            try
            {
                candidate.Connect(250);
                connected = candidate;
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                candidate.Dispose();
                if (timer.Elapsed >= timeout)
                {
                    connected = null;
                    return false;
                }
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Starts the elevated helper only when no existing server accepted a connection.</summary>
    private static void StartServer(string sid)
    {
        if (_serverProcess is not null && !_serverProcess.HasExited)
            throw new IOException("The cache-permission helper is already running but did not accept a connection.");

        string executable = Environment.ProcessPath ??
            throw new InvalidOperationException("The cache-permission helper executable is unavailable.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };
        start.ArgumentList.Add(LockScreenCacheAccess.ServerArgument);
        start.ArgumentList.Add(sid);
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            Process? process = Process.Start(start);
            if (process is null) throw new InvalidOperationException("The cache-permission server could not be started.");
            _serverProcess?.Dispose();
            _serverProcess = process;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new UnauthorizedAccessException("Administrator approval for the lock-screen cache repair was cancelled.", ex);
        }
    }

    /// <summary>Waits for the approved server, failing fast when the helper process exits.</summary>
    private static void ConnectWithRetry(NamedPipeClientStream client)
    {
        var timer = Stopwatch.StartNew();
        while (true)
        {
            if (_serverProcess is { } server && server.HasExited)
                throw new UnauthorizedAccessException(
                    "The cache-permission helper exited before accepting a connection.");
            try
            {
                client.Connect(1000);
                return;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                if (timer.Elapsed >= TimeSpan.FromSeconds(60))
                    throw new UnauthorizedAccessException("The cache-permission server did not become ready in time.", ex);
                Thread.Sleep(100);
            }
        }
    }
}
