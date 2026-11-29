using System.Security.AccessControl;
using System.Security.Principal;

namespace G19Control.Core.Interop.Sandbox;

/// <summary>
/// Explicit ACLs for the small set of filesystem resources a worker may touch. File ACLs are
/// amended but never stripped, because the host still needs its own rights on those paths. Named
/// pipes get their protected DACL at creation time in <see cref="SandboxPipe"/>.
/// </summary>
public static class SandboxAcl
{
    public static void GrantReadFile(string path, SecurityIdentifier sid)
    {
        var file = new FileInfo(Path.GetFullPath(path));
        var security = file.GetAccessControl();
        if (AddRuleIfMissing(security, new FileSystemAccessRule(
                sid, FileSystemRights.ReadAndExecute, AccessControlType.Allow)))
            file.SetAccessControl(security);
        GrantTraverseAncestors(file.FullName, sid);
    }

    public static void GrantReadDirectory(string path, SecurityIdentifier sid)
    {
        var directory = Directory.CreateDirectory(Path.GetFullPath(path));
        var security = directory.GetAccessControl();
        if (AddRuleIfMissing(security, new FileSystemAccessRule(
                sid,
                FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow)))
            directory.SetAccessControl(security);
        GrantTraverseAncestors(directory.FullName, sid);
    }

    public static void GrantReadWriteDirectory(string path, SecurityIdentifier sid)
    {
        var directory = Directory.CreateDirectory(Path.GetFullPath(path));
        var security = directory.GetAccessControl();
        if (AddRuleIfMissing(security, new FileSystemAccessRule(
                sid,
                FileSystemRights.ReadAndExecute | FileSystemRights.Write
                    | FileSystemRights.CreateFiles | FileSystemRights.CreateDirectories,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow)))
            directory.SetAccessControl(security);
        GrantTraverseAncestors(directory.FullName, sid);
    }

    /// <summary>
    /// Grants traverse only, never list/read, on the directories leading to an allowed resource.
    /// A failure on an ancestor is deliberately ignored: the worker then simply cannot open the
    /// resource, which is a fail-closed outcome rather than a fallback to full trust.
    /// </summary>
    private static void GrantTraverseAncestors(string path, SecurityIdentifier sid)
    {
        var fullPath = Path.GetFullPath(path);
        var profileRoot = Path.GetFullPath(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        var parent = Directory.GetParent(fullPath);
        while (parent is not null)
        {
            // Writing an ACE to the user profile root can block indefinitely on some Windows
            // builds. Everything below it (AppData and the app's own folders) is enough for the
            // worker; anything above it is either inherited or denied already.
            if (string.Equals(parent.FullName, profileRoot, StringComparison.OrdinalIgnoreCase))
                break;

            try
            {
                var security = parent.GetAccessControl();
                if (AddRuleIfMissing(security, new FileSystemAccessRule(
                        sid, FileSystemRights.Traverse, AccessControlType.Allow)))
                    parent.SetAccessControl(security);
            }
            catch (UnauthorizedAccessException)
            {
                // The kernel will deny the worker's open; no unprotected path is substituted.
            }
            catch (DirectoryNotFoundException)
            {
                // An intermediate directory vanished; the open will fail as well.
            }

            var next = parent.Parent;
            if (next is null || string.Equals(next.FullName, parent.FullName, StringComparison.Ordinal))
                break;
            parent = next;
        }
    }

    /// <summary>
    /// Adds an ACE only when the same SID, rights and inheritance are not already effective.
    /// Repeating the write on every start grew stale descriptors and, on some Windows builds,
    /// made the synchronous ACL persist call spin forever on user-profile directories.
    /// </summary>
    private static bool AddRuleIfMissing(FileSystemSecurity security, FileSystemAccessRule rule)
    {
        foreach (AuthorizationRule existing in security.GetAccessRules(
                     includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
        {
            if (existing is not FileSystemAccessRule fileRule
                || fileRule.AccessControlType != rule.AccessControlType
                || !fileRule.IdentityReference.Equals(rule.IdentityReference)
                || fileRule.FileSystemRights != rule.FileSystemRights
                || fileRule.InheritanceFlags != rule.InheritanceFlags
                || fileRule.PropagationFlags != rule.PropagationFlags)
            {
                continue;
            }

            return false;
        }

        security.AddAccessRule(rule);
        return true;
    }
}
