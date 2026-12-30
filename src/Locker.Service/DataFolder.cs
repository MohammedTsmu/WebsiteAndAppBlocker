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

        var folder = new DirectoryInfo(Product.DataFolder);
        if (folder.Exists) folder.SetAccessControl(rules); else folder.Create(rules);
        return folder.FullName;
    }
}
