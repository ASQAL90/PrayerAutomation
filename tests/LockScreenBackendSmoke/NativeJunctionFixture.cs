using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

/// <summary>Creates scratch junctions without requiring a shell or symbolic-link privilege.</summary>
internal static class NativeJunctionFixture
{
    internal static void Create(string path, string target)
    {
        if (Directory.Exists(path) || File.Exists(path))
            throw new IOException("The junction fixture path already exists.");
        string fullTarget = Path.GetFullPath(target);
        if (!Directory.Exists(fullTarget)) throw new DirectoryNotFoundException(fullTarget);
        byte[] substitute = Encoding.Unicode.GetBytes(@"\??\" + fullTarget);
        byte[] printable = Encoding.Unicode.GetBytes(fullTarget);
        byte[] buffer = new byte[16 + substitute.Length + 2 + printable.Length + 2];
        using (var writer = new BinaryWriter(new MemoryStream(buffer)))
        {
            writer.Write(0xA0000003u); // IO_REPARSE_TAG_MOUNT_POINT
            writer.Write(checked((ushort)(buffer.Length - 8)));
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write(checked((ushort)substitute.Length));
            writer.Write(checked((ushort)(substitute.Length + 2)));
            writer.Write(checked((ushort)printable.Length));
            writer.Write(substitute);
            writer.Write((ushort)0);
            writer.Write(printable);
            writer.Write((ushort)0);
        }
        Directory.CreateDirectory(path);
        try
        {
            using SafeFileHandle handle = CreateFile(path, 0x40000000, 7, IntPtr.Zero, 3,
                0x02200000, IntPtr.Zero); // GENERIC_WRITE, BACKUP_SEMANTICS | OPEN_REPARSE_POINT
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!DeviceIoControl(handle, 0x000900A4, buffer, buffer.Length,
                    IntPtr.Zero, 0, out _, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        catch
        {
            Directory.Delete(path, recursive: false);
            throw;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code,
        byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
