using System.Security.AccessControl;
using System.Security.Principal;
using Locker.Core;

namespace Locker.Service;

static class DataFolder
{
    /// <summary>Creates the folder so that only Windows and administrators can open it.</summary>
    public static string Prepare()
    {
        var rules = new DirectorySecurity();
        rules.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var who in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            rules.AddAccessRule(new(new SecurityIdentifier(who, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        rules.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));

        // Anyone may create a folder in ProgramData. One that somebody else made, or that leads elsewhere, is not ours to use.
        for (var attempt = 1; ; attempt++)
        {
            var folder = new DirectoryInfo(Product.DataFolder);
            if (folder.Exists && !Trusted(folder)) SetAside(folder);
            folder.Refresh();
            if (folder.Exists) folder.SetAccessControl(rules); else folder.Create(rules);
            folder.Refresh();
            if (Trusted(folder))
            {
                foreach (var item in folder.GetFileSystemInfos().Where(i => !Trusted(i))) SetAside(item);
                return folder.FullName;
            }
            if (attempt == 5) throw new IOException("The data folder keeps being replaced");
        }
    }

    // Renamed, not deleted: it may be something the person wants back.
    static void SetAside(FileSystemInfo item) => Directory.Move(item.FullName, $"{Product.DataFolder}.unsafe-{Guid.NewGuid():N}");

    static bool Trusted(FileSystemInfo item)
    {
        if (item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        FileSystemSecurity rules = item is DirectoryInfo d ? d.GetAccessControl(AccessControlSections.Owner) : ((FileInfo)item).GetAccessControl(AccessControlSections.Owner);
        return rules.GetOwner(typeof(SecurityIdentifier)) is SecurityIdentifier owner
            && (owner.IsWellKnown(WellKnownSidType.LocalSystemSid) || owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid));
    }
}
