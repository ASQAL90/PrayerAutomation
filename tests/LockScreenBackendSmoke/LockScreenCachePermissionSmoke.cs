using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using PrayerAutomation.UI;

/// <summary>Checks real DACL coverage only on generated NTFS scratch, never SystemData.</summary>
internal static class LockScreenCachePermissionSmoke
{
    internal static void VerifySupportedImagesGranted(string root, bool fallback = false)
    {
        string cache = Path.Combine(root, "permission-coverage", "ReadOnly");
        string slot = Path.Combine(cache, fallback ? "LockScreen_Z" : "LockScreen_A");
        FileSystemRights expected = fallback
            ? FileSystemRights.Read | FileSystemRights.Delete | FileSystemRights.WriteAttributes
            : FileSystemRights.Modify;
        Directory.CreateDirectory(slot);
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier owner = identity.User!;
        var recipient = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null);
        string[] supported = ["LockScreen.jpg", "LockScreen___0194_0194.jpg", "LockScreen___1920_1080_notdimmed.jpg"];
        string[] unsupported = ["LockScreen___1920_.jpg", "LockScreen___1920__notdimmed.jpg", "keep.txt"];
        var before = new Dictionary<string, string>();
        var beforeOwners = new Dictionary<string, IdentityReference>();
        foreach (string name in supported.Concat(unsupported))
        {
            string file = Path.Combine(slot, name);
            File.WriteAllText(file, "synthetic-cache-only");
            var security = new FileInfo(file).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(owner, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(recipient, FileSystemRights.Read, AccessControlType.Allow));
            new FileInfo(file).SetAccessControl(security);
            before[name] = security.GetSecurityDescriptorSddlForm(AccessControlSections.Access | AccessControlSections.Owner);
            beforeOwners[name] = security.GetOwner(typeof(SecurityIdentifier)) ??
                throw new InvalidOperationException("Synthetic file owner is unavailable: " + name);
        }
        var handles = new List<SafeFileHandle>();
        try
        {
            LockScreenCachePermissionHelper.GrantSlotAccess(cache, slot, recipient.Value, handles);
            foreach (string name in supported)
            {
                var security = new FileInfo(Path.Combine(slot, name)).GetAccessControl(
                    AccessControlSections.Access | AccessControlSections.Owner);
                FileSystemAccessRule[] rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                    .Cast<FileSystemAccessRule>().ToArray();
                Require(rules.Any(rule => rule.IdentityReference.Equals(recipient) &&
                    rule.AccessControlType == AccessControlType.Allow &&
                     (rule.FileSystemRights & expected) == expected &&
                     (!fallback || (rule.FileSystemRights & FileSystemRights.WriteData) == 0)),
                     "The permission helper must grant the intended cache rights to " + name);
                Require(object.Equals(security.GetOwner(typeof(SecurityIdentifier)), beforeOwners[name]) &&
                    rules.Any(rule => rule.IdentityReference.Equals(owner) &&
                        rule.FileSystemRights == FileSystemRights.FullControl),
                    "Grant must preserve file owner and existing FullControl ACE: " + name);
            }
            foreach (string name in unsupported)
                Require(new FileInfo(Path.Combine(slot, name)).GetAccessControl(
                    AccessControlSections.Access | AccessControlSections.Owner).GetSecurityDescriptorSddlForm(
                        AccessControlSections.Access | AccessControlSections.Owner) == before[name],
                    "Unsupported image ACL must remain identical: " + name);
        }
        finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
        Console.WriteLine("PASS: actual protected DACLs grant every supported numbered image; owner/other ACEs and unsupported files remain unchanged.");
    }

    internal static void VerifyRejectedTargets(string root)
    {
        string cache = Path.Combine(root, "permission-rejection", "ReadOnly");
        string outside = Path.Combine(root, "permission-rejection", "Outside");
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(outside);
        string sentinel = Path.Combine(outside, "LockScreen.jpg");
        File.WriteAllText(sentinel, "external-sentinel");
        string fileAcl = new FileInfo(sentinel).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        string directoryAcl = new DirectoryInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        string recipient = new SecurityIdentifier(WellKnownSidType.BuiltinGuestsSid, null).Value;
        string junction = Path.Combine(cache, "LockScreen_A");
        NativeJunctionFixture.Create(junction, outside);
        string hardlinkSlot = Path.Combine(cache, "LockScreen_B");
        Directory.CreateDirectory(hardlinkSlot);
        if (!CreateHardLink(Path.Combine(hardlinkSlot, "LockScreen.jpg"), sentinel, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        foreach (string rejected in new[] { outside, junction, hardlinkSlot })
        {
            var handles = new List<SafeFileHandle>();
            bool denied = false;
            try { LockScreenCachePermissionHelper.GrantSlotAccess(cache, rejected, recipient, handles); }
            catch (UnauthorizedAccessException) { denied = true; }
            finally { foreach (SafeFileHandle handle in handles) handle.Dispose(); }
            Require(denied, "Out-of-root, junction and hardlink targets must be denied: " + rejected);
            Require(File.ReadAllText(sentinel) == "external-sentinel" &&
                new FileInfo(sentinel).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access) == fileAcl &&
                new DirectoryInfo(outside).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access) == directoryAcl,
                "Rejected targets must not change external content or DACLs.");
        }
        Directory.Delete(junction, recursive: false);
        Console.WriteLine("PASS: ACL grants reject out-of-root, junction and hardlink targets without changing external content or DACLs.");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string name, string existing, IntPtr security);

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
