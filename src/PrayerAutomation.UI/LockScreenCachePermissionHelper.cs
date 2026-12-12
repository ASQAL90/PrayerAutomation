using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace PrayerAutomation.UI;

/// <summary>Short-lived elevated helper that grants cache ACLs only through pinned no-follow handles.</summary>
internal static class LockScreenCachePermissionHelper
{
    private const uint MaximumAllowed = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint BackupSemantics = 0x02000000;
    private const uint DaclSecurityInformation = 0x00000004;
    private const uint SeFileObject = 1;
    private const uint ErrorSuccess = 0;
    private const uint FileAttributeReparsePoint = 0x00000400;
    private const uint FileAttributeDirectory = 0x00000010;

    /// <summary>Runs before WPF windows and before the single-instance mutex.</summary>
    internal static bool TryHandleCommandLine(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length != 2 || !string.Equals(args[0], LockScreenCacheAccess.HelperArgument, StringComparison.Ordinal))
            return false;
        try { exitCode = GrantCurrentUserAccess(new SecurityIdentifier(args[1]).Value); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or
            ArgumentException or Win32Exception)
        {
            AppLogger.Write("lock-screen.cache-permission-helper", ex);
            exitCode = 1;
        }
        return true;
    }

    /// <summary>Returns true when the arguments request the session-scoped permission server.</summary>
    internal static bool IsServerCommand(string[] args) => args.Length == 3 &&
        string.Equals(args[0], LockScreenCacheAccess.ServerArgument, StringComparison.Ordinal);

    /// <summary>Runs the elevated server until the parent application exits.</summary>
    internal static async Task<int> RunServerAsync(string[] args)
    {
        if (!IsServerCommand(args)) return 2;
        try
        {
            string targetSid = new SecurityIdentifier(args[1]).Value;
            if (!int.TryParse(args[2], out int parentPid) || parentPid <= 0) return 2;
            return await RunCacheServerAsync(targetSid, parentPid).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or Win32Exception or OperationCanceledException)
        {
            AppLogger.Write("lock-screen.cache-permission-server", ex);
            return 1;
        }
    }

    /// <summary>Accepts only bounded grant requests from the original user's SID.</summary>
    private static async Task<int> RunCacheServerAsync(string targetSid, int parentPid)
    {
        string pipeName = "AyoJamaah.LockScreen." + targetSid;
        using var shutdown = new CancellationTokenSource();
        Task watchdog = WatchParentAsync(parentPid, shutdown);
        Task server = AcceptRequestsAsync(pipeName, targetSid, shutdown.Token);
        await Task.WhenAny(server, watchdog).ConfigureAwait(false);
        shutdown.Cancel();
        try { await server.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        return 0;
    }

    /// <summary>Stops the server when its owning application process is no longer present.</summary>
    private static async Task WatchParentAsync(int parentPid, CancellationTokenSource shutdown)
    {
        while (!shutdown.IsCancellationRequested)
        {
            try
            {
                using Process process = Process.GetProcessById(parentPid);
                if (process.HasExited) break;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                break;
            }
            try { await Task.Delay(1000, shutdown.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
        }
        shutdown.Cancel();
    }

    /// <summary>Creates the ACL-restricted server pipe without extra open-mode flags.</summary>
    /// <remarks>
    /// <c>additionalAccessRights</c> is OR'd into <c>CreateNamedPipe</c>'s <c>dwOpenMode</c>.
    /// Passing <see cref="PipeAccessRights.ReadWrite"/> there injects attribute/extended-attribute
    /// bits that Windows rejects with <c>ERROR_INVALID_PARAMETER</c>; leave it at the default.
    /// </remarks>
    internal static NamedPipeServerStream CreateServerPipe(string pipeName, PipeSecurity security) =>
        NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);

    /// <summary>Serves bounded ping/grant requests one connection at a time.</summary>
    private static async Task AcceptRequestsAsync(string pipeName, string targetSid, CancellationToken cancellationToken)
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(targetSid),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        int listenAttempts = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = CreateServerPipe(pipeName, security);
                listenAttempts = 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A previous instance may still be closing; retry a few times, then exit so
                // the client fails fast instead of waiting for a helper that never listens.
                AppLogger.Write("lock-screen.cache-permission-server-listen", ex);
                if (++listenAttempts >= 3) throw;
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                continue;
            }
            try
            {
                // Keep one pipe instance listening so a refresh never sees a gap
                // between requests and opens a second UAC prompt.
                while (!cancellationToken.IsCancellationRequested)
                {
                    await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        await HandleRequestAsync(pipe, targetSid, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // A client that disconnects mid-request must not terminate the server.
                        AppLogger.Write("lock-screen.cache-permission-server-connection", ex);
                    }
                    finally
                    {
                        try { pipe.Disconnect(); }
                        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
            finally
            {
                pipe.Dispose();
            }
        }
    }

    /// <summary>Reads one bounded request and writes one bounded response.</summary>
    private static async Task HandleRequestAsync(NamedPipeServerStream pipe, string targetSid,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(pipe, Encoding.ASCII, false, 32, leaveOpen: true);
        string request = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) ?? "";
        int exitCode = 0;
        string? error = null;
        if (string.Equals(request, "ping", StringComparison.Ordinal))
        {
            // Health check only; PrepareServer verifies the helper is still alive.
        }
        else if (string.Equals(request, "grant", StringComparison.Ordinal))
        {
            try
            {
                exitCode = GrantCurrentUserAccess(targetSid);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                UnauthorizedAccessException or InvalidOperationException or Win32Exception)
            {
                exitCode = 1;
                error = ex.GetType().Name;
                AppLogger.Write("lock-screen.cache-permission-server-request", ex);
            }
        }
        else
        {
            exitCode = 1;
            error = "UnsupportedRequest";
        }
        string response = JsonSerializer.Serialize(new LockScreenCachePermissionResponse(exitCode, error));
        try
        {
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 256, leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(response.AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The client may disconnect after a health check; keep serving.
        }
    }

    /// <summary>Grants only expected cache paths; no recursive path-based ACL tool is used.</summary>
    private static int GrantCurrentUserAccess(string targetSid)
    {
        string root = LockScreenCacheAccess.CacheRootForSid(targetSid);
        if (!Directory.Exists(root)) return 2;
        var handles = new List<SafeFileHandle>();
        // SeRestorePrivilege supplies WRITE_DAC on protected cache objects. It must
        // be enabled before CreateFile computes the handle's granted access mask.
        using var restorePrivilege = new PrivilegeScope("SeRestorePrivilege");
        try
        {
            SafeFileHandle rootHandle = OpenPinned(root, isDirectory: true, handles);
            GrantAccess(rootHandle, targetSid, isDirectory: true);
            foreach (string directory in Directory.EnumerateDirectories(root, "LockScreen_*", SearchOption.TopDirectoryOnly))
            {
                try { GrantSlotAccess(root, directory, targetSid, handles); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
                {
                    AppLogger.WriteInfo("lock-screen.cache-permission-helper",
                        $"slot={Path.GetFileName(directory)} action=skip category={ex.GetType().Name}");
                }
            }
            AppLogger.WriteInfo("lock-screen.cache-permission-helper",
                "scope=current-user-cache operation=grant-modify exitCode=0 ownership=unchanged traversal=pinned-no-follow");
            return 0;
        }
        finally
        {
            for (int index = handles.Count - 1; index >= 0; index--) handles[index].Dispose();
        }
    }

    /// <summary>Grants one slot through the same pinned handles as the current-user helper.</summary>
    internal static void GrantSlotAccess(string root, string directory, string targetSid, List<SafeFileHandle> handles)
    {
        LockScreenCacheAccess.ValidateCacheTarget(root, Path.Combine(directory, LockScreenCacheAccess.MainImageFileName));
        SafeFileHandle directoryHandle = OpenPinned(directory, isDirectory: true, handles);
        bool fallbackSlot = Path.GetFileName(directory).Equals(LockScreenCacheAccess.FallbackSlotName, StringComparison.OrdinalIgnoreCase);
        GrantAccess(directoryHandle, targetSid, isDirectory: true, fallbackSlot);
        foreach (string image in LockScreenCacheAccess.EnumerateSupportedImages(root, directory))
            GrantAccess(OpenPinned(image, isDirectory: false, handles), targetSid, isDirectory: false, fallbackSlot);
    }


    /// <summary>Pins a file identity and rejects reparse points and multi-linked files before ACL changes.</summary>
    internal static SafeFileHandle OpenPinned(string path, bool isDirectory, List<SafeFileHandle> handles)
    {
        // MAXIMUM_ALLOWED both grants the access permitted by the existing DACL and
        // suppresses SetSecurityInfo propagation into descendant objects.
        var handle = CreateFile(path, MaximumAllowed, FileShare.Read | FileShare.Write,
            IntPtr.Zero, FileMode.Open, OpenReparsePoint | BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }
        handles.Add(handle);
        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if ((info.Attributes & FileAttributeReparsePoint) != 0)
            throw new UnauthorizedAccessException("A cache path changed to a reparse point before its ACL operation.");
        bool actualDirectory = (info.Attributes & FileAttributeDirectory) != 0;
        if (actualDirectory != isDirectory)
            throw new UnauthorizedAccessException("A cache path changed its file/directory type before its ACL operation.");
        if (!actualDirectory && info.NumberOfLinks > 1)
            throw new UnauthorizedAccessException("A multi-linked cache file is not accepted for an ACL operation.");
        return handle;
    }

    /// <summary>Preserves the DACL; the fallback grants only the rights needed for inspection and explicit cleanup.</summary>
    private static void GrantAccess(SafeFileHandle handle, string targetSid, bool isDirectory, bool fallbackSlot = false)
    {
        string current = ReadDaclSddl(handle);
        // MAXIMUM_ALLOWED on the pinned container handle suppresses descendant
        // propagation; OICI here only supplies rights to future staging files.
        string inheritance = isDirectory ? "OICI" : "";
        // FILE_GENERIC_READ + DELETE + FILE_WRITE_ATTRIBUTES for fallback images.
        string access = fallbackSlot ? (isDirectory ? "0x001200A9" : "0x00130189") : "0x001301BF";
        string ace = $"(A;{inheritance};{access};;;{targetSid})";
        string updated = (string.IsNullOrWhiteSpace(current) ? "D:" : current.TrimEnd()) + ace;
        IntPtr descriptor = IntPtr.Zero;
        try
        {
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor(updated, 1, out descriptor, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!GetSecurityDescriptorDacl(descriptor, out bool present, out IntPtr dacl, out bool _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!present) throw new InvalidOperationException("The updated cache ACL has no DACL.");
            uint result = SetSecurityInfo(handle, SeFileObject, DaclSecurityInformation,
                IntPtr.Zero, IntPtr.Zero, dacl, IntPtr.Zero);
            if (result != ErrorSuccess) throw new Win32Exception((int)result);
        }
        finally
        {
            if (descriptor != IntPtr.Zero) LocalFree(descriptor);
        }
    }

    /// <summary>Reads the existing DACL as SDDL through the already pinned handle.</summary>
    private static string ReadDaclSddl(SafeFileHandle handle)
    {
        IntPtr descriptor = IntPtr.Zero;
        IntPtr text = IntPtr.Zero;
        try
        {
            uint result = GetSecurityInfo(handle, SeFileObject, DaclSecurityInformation,
                out _, out _, out _, out _, out descriptor);
            if (result != ErrorSuccess) throw new Win32Exception((int)result);
            if (!ConvertSecurityDescriptorToStringSecurityDescriptor(descriptor, 1,
                    DaclSecurityInformation, out text, out _))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return Marshal.PtrToStringUni(text) ?? "D:";
        }
        finally
        {
            if (text != IntPtr.Zero) LocalFree(text);
            if (descriptor != IntPtr.Zero) LocalFree(descriptor);
        }
    }

    /// <summary>Enables one token privilege and restores its previous state before helper exit.</summary>
    private sealed class PrivilegeScope : IDisposable
    {
        private const uint TokenAdjustPrivileges = 0x0020;
        private const uint TokenQuery = 0x0008;
        private const uint PrivilegeEnabled = 0x00000002;
        private readonly IntPtr _token;
        private TokenPrivileges _previous;
        private bool _restored;

        internal PrivilegeScope(string privilegeName)
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out _token))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (!LookupPrivilegeValue(null, privilegeName, out Luid luid))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                var requested = new TokenPrivileges
                {
                    PrivilegeCount = 1,
                    Privileges = new LuidAndAttributes { Luid = luid, Attributes = PrivilegeEnabled }
                };
                if (!AdjustTokenPrivileges(_token, false, ref requested,
                        Marshal.SizeOf<TokenPrivileges>(), out _previous, out _))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                int error = Marshal.GetLastWin32Error();
                if (error != 0) throw new Win32Exception(error);
                AppLogger.WriteInfo("lock-screen.cache-permission-helper",
                    $"operation=privilege-enable privilege={privilegeName} previousCount={_previous.PrivilegeCount}");
            }
            catch
            {
                CloseHandle(_token);
                _token = IntPtr.Zero;
                throw;
            }
        }

        /// <summary>Restores the exact previous privilege state; helper exit is the final backstop.</summary>
        public void Dispose()
        {
            if (_restored || _token == IntPtr.Zero) return;
            _restored = true;
            try
            {
                TokenPrivileges previous = _previous;
                if (!AdjustTokenPrivileges(_token, false, ref previous, 0, IntPtr.Zero, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                int error = Marshal.GetLastWin32Error();
                if (error != 0) throw new Win32Exception(error);
                AppLogger.WriteInfo("lock-screen.cache-permission-helper", "operation=privilege-restore result=ok");
            }
            catch (Exception ex)
            {
                // Do not mask the cache error. The short-lived helper token is destroyed on exit.
                AppLogger.Write("lock-screen.cache-permission-restore", ex);
            }
            finally
            {
                CloseHandle(_token);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        internal uint LowPart;
        internal int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LuidAndAttributes
    {
        internal Luid Luid;
        internal uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        internal uint PrivilegeCount;
        internal LuidAndAttributes Privileges;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges,
        ref TokenPrivileges newState, int bufferLength, out TokenPrivileges previousState, out int returnLength);

    [DllImport("advapi32.dll", EntryPoint = "AdjustTokenPrivileges", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges,
        ref TokenPrivileges newState, int bufferLength, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Win32 metadata used to reject links without following them.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        internal uint Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        internal System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        internal System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        internal uint VolumeSerialNumber;
        internal uint FileSizeHigh;
        internal uint FileSizeLow;
        internal uint NumberOfLinks;
        internal uint FileIndexHigh;
        internal uint FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, FileShare shareMode,
        IntPtr securityAttributes, FileMode creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern uint GetSecurityInfo(SafeHandle handle, uint objectType, uint securityInformation,
        out IntPtr owner, out IntPtr group, out IntPtr dacl, out IntPtr sacl, out IntPtr securityDescriptor);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern uint SetSecurityInfo(SafeHandle handle, uint objectType, uint securityInformation,
        IntPtr owner, IntPtr group, IntPtr dacl, IntPtr sacl);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertSecurityDescriptorToStringSecurityDescriptor(IntPtr securityDescriptor,
        uint requestedStringRevision, uint securityInformation, out IntPtr stringSecurityDescriptor, out uint stringLength);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string stringSecurityDescriptor,
        uint stringRevision, out IntPtr securityDescriptor, out uint securityDescriptorSize);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSecurityDescriptorDacl(IntPtr securityDescriptor,
        [MarshalAs(UnmanagedType.Bool)] out bool daclPresent, out IntPtr dacl,
        [MarshalAs(UnmanagedType.Bool)] out bool daclDefaulted);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
