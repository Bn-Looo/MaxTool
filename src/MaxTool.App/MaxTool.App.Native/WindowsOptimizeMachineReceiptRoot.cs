using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;

namespace MaxTool.App.Native;

internal static class WindowsOptimizeMachineReceiptRoot
{
	private static readonly SecurityIdentifier Administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

	private static readonly SecurityIdentifier SystemAccount = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);

	internal static string PathForWindows()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolderOption.DoNotVerify), "MaxTool-MachinePreferences-v1");
	}

	internal static void Verify(string root, bool create)
	{
		if (root != PathForWindows() || !Path.IsPathFullyQualified(root) || !WindowsOptimizeMachineProfile.IsAuthorizedAdministrator())
		{
			throw new UnauthorizedAccessException("The machine receipt folder is restricted to interactive administrators.");
		}
		DirectoryInfo directoryInfo = new DirectoryInfo(root);
		for (DirectoryInfo? parent = directoryInfo.Parent; parent != null; parent = parent.Parent)
		{
			if ((File.GetAttributes(parent.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
			{
				throw new InvalidDataException("Unexpected machine receipt parent.");
			}
		}
		bool flag;
		try
		{
			flag = (File.GetAttributes(root) & FileAttributes.Directory) != 0;
		}
		catch (FileNotFoundException)
		{
			flag = false;
		}
		catch (DirectoryNotFoundException)
		{
			flag = false;
		}
		if (!flag)
		{
			if (!create)
			{
				return;
			}
			DirectorySecurity directorySecurity = new DirectorySecurity();
			directorySecurity.SetOwner(Administrators);
			directorySecurity.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
			SecurityIdentifier[] array = new SecurityIdentifier[2] { Administrators, SystemAccount };
			foreach (SecurityIdentifier identity in array)
			{
				directorySecurity.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
			}
			directoryInfo.Create(directorySecurity);
		}
		VerifyDirectory(directoryInfo, requireProtected: true);
	}

	private static void VerifyDirectory(DirectoryInfo directory, bool requireProtected)
	{
		if ((File.GetAttributes(directory.FullName) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
		{
			throw new InvalidDataException("Untrusted machine receipt folder.");
		}
		DirectorySecurity accessControl = directory.GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
		if ((requireProtected && !accessControl.AreAccessRulesProtected) || accessControl.GetOwner(typeof(SecurityIdentifier)) is not { } owner || !Trusted(owner))
		{
			throw new InvalidDataException("The machine receipt folder has an unexpected owner or inheritance.");
		}
		FileSystemAccessRule[] array = accessControl.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
		if (array.Length != 2 || array.Any((FileSystemAccessRule rule) => rule.AccessControlType != 0 || !Trusted(rule.IdentityReference) || (rule.FileSystemRights & FileSystemRights.FullControl) != FileSystemRights.FullControl) || !array.Any((FileSystemAccessRule rule) => rule.IdentityReference.Equals(Administrators)) || !array.Any((FileSystemAccessRule rule) => rule.IdentityReference.Equals(SystemAccount)))
		{
			throw new InvalidDataException("The machine receipt folder has unexpected permissions.");
		}
	}

	private static bool Trusted(IdentityReference owner)
	{
		if (!owner.Equals(Administrators))
		{
			return owner.Equals(SystemAccount);
		}
		return true;
	}
}
