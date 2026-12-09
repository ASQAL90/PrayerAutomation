using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PrayerAutomation.UI;

/// <summary>Verifies the production helper pipe and the production ping exchange on Windows.</summary>
internal static class LockScreenPermissionPipeSmoke
{
    /// <summary>Creates the exact production server pipe and completes one production ping.</summary>
    internal static async Task VerifyServerPipeAcceptsClientAsync()
    {
        string pipeName = "AyoJamaah.LockScreen.Smoke." + Guid.NewGuid().ToString("N");
        var security = new PipeSecurity();
        using (var identity = WindowsIdentity.GetCurrent())
        {
            security.AddAccessRule(new PipeAccessRule(identity.User!,
                PipeAccessRights.ReadWrite, AccessControlType.Allow));
        }

        using NamedPipeServerStream server = LockScreenCachePermissionHelper.CreateServerPipe(pipeName, security);
        Task listening = server.WaitForConnectionAsync();
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.None);
        await client.ConnectAsync(5000);
        await listening.WaitAsync(TimeSpan.FromSeconds(5));
        if (!server.IsConnected || !client.IsConnected)
            throw new InvalidOperationException("The production ACL pipe did not accept its client.");

        Task reply = Task.Run(async () =>
        {
            using var reader = new StreamReader(server, Encoding.ASCII, false, 32, leaveOpen: true);
            string? request = await reader.ReadLineAsync();
            if (request != "ping") throw new InvalidOperationException("Unexpected helper request: " + request);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), 256, leaveOpen: true)
            {
                AutoFlush = true
            };
            await writer.WriteLineAsync(JsonSerializer.Serialize(new LockScreenCachePermissionResponse(0, null)));
        });

        // This is the production request path. It must not set PipeStream timeouts,
        // which throw InvalidOperationException even after a successful connection.
        LockScreenCachePermissionClient.ExchangePing(client);
        await reply.WaitAsync(TimeSpan.FromSeconds(5));
        Console.WriteLine("PASS: the permission helper pipe accepts a client and the production ping exchange completes.");
    }
}
