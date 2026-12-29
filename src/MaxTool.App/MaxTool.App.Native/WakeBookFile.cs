using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using MaxTool.Core.Services;

namespace MaxTool.App.Native;

public sealed class WakeBookFile : IWakeBookStore
{
	private sealed class Held : IDisposable
	{
		[CompilerGenerated]
		private Mutex _003Cm_003EP;

		public Held(Mutex m)
		{
			_003Cm_003EP = m;
		}

		public void Dispose()
		{
			_003Cm_003EP.ReleaseMutex();
			_003Cm_003EP.Dispose();
		}
	}

	private readonly string file;

	private readonly Func<byte[], byte[]> seal;

	private readonly Func<byte[], byte[]> unseal;

	private readonly Action<string> check;

	internal WakeBookFile(string file, Func<byte[], byte[]> seal, Func<byte[], byte[]> unseal, Action<string> check)
	{
		this.file = file;
		this.seal = seal;
		this.unseal = unseal;
		this.check = check;
	}

	public static WakeBookFile ForMachine()
	{
		string root = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify);
		using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
		string path = windowsIdentity.User?.Value ?? throw new UnauthorizedAccessException();
		if (string.IsNullOrWhiteSpace(root))
		{
			throw new IOException("缺少系统程序目录");
		}
		return new WakeBookFile(Path.Combine(root, "MaxTool-WakeRecovery", path, "wake-originals-v2.bin"), (byte[] raw) => ProtectedData.Protect(ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser), null, DataProtectionScope.LocalMachine), (byte[] raw) => ProtectedData.Unprotect(ProtectedData.Unprotect(raw, null, DataProtectionScope.LocalMachine), null, DataProtectionScope.CurrentUser), delegate(string p)
		{
			CheckLocalStore(root, p);
		});
	}

	private static bool Trusted(string? sid)
	{
		switch (sid)
		{
		case "S-1-5-18":
		case "S-1-5-32-544":
		case "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464":
			return true;
		default:
			return false;
		}
	}

	private static void CheckLocalStore(string root, string file)
	{
		string fullPath = Path.GetFullPath(file);
		root = Path.GetFullPath(root);
		ReadOnlySpan<char> readOnlySpan = Path.TrimEndingDirectorySeparator(root);
		char reference = Path.DirectorySeparatorChar;
		if (!fullPath.StartsWith(string.Concat(readOnlySpan, new ReadOnlySpan<char>(ref reference)), StringComparison.OrdinalIgnoreCase) || new DriveInfo(Path.GetPathRoot(fullPath) ?? throw new IOException("Missing path component.")).DriveType != DriveType.Fixed)
		{
			throw new UnauthorizedAccessException();
		}
		string? text = fullPath;
		while (text != null && !EqVolume(text))
		{
			FileAttributes attributes;
			try
			{
				attributes = File.GetAttributes(text);
			}
			catch (FileNotFoundException)
			{
				text = Path.GetDirectoryName(text);
				continue;
			}
			catch (DirectoryNotFoundException)
			{
				text = Path.GetDirectoryName(text);
				continue;
			}
			if ((attributes & FileAttributes.ReparsePoint) != 0)
			{
				throw new UnauthorizedAccessException();
			}
			if (text.Length >= root.Length)
			{
				FileSystemSecurity obj = (((attributes & FileAttributes.Directory) != 0) ? ((FileSystemSecurity)new DirectoryInfo(text).GetAccessControl()) : ((FileSystemSecurity)new FileInfo(text).GetAccessControl()));
				if (!Trusted(obj.GetOwner(typeof(SecurityIdentifier))?.Value))
				{
					throw new UnauthorizedAccessException();
				}
				foreach (FileSystemAccessRule accessRule in obj.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)))
				{
					if (accessRule.AccessControlType == AccessControlType.Allow && !Trusted(accessRule.IdentityReference.Value) && (!(accessRule.IdentityReference.Value == "S-1-3-0") || !accessRule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly)) && ((accessRule.FileSystemRights & (FileSystemRights.Write | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership)) != 0 || (accessRule.FileSystemRights & (FileSystemRights)1342177280) != 0))
					{
						throw new UnauthorizedAccessException();
					}
				}
			}
			text = Path.GetDirectoryName(text);
		}
		static bool EqVolume(string p)
		{
			return string.Equals(Path.TrimEndingDirectorySeparator(p), Path.TrimEndingDirectorySeparator(Path.GetPathRoot(p) ?? throw new IOException("Missing path component.")), StringComparison.OrdinalIgnoreCase);
		}
	}

	public IDisposable Lease()
	{
		string text = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant()))).Substring(0, 24);
		Mutex mutex = new Mutex(initiallyOwned: false, "Global\\MaxTool-WakeBook-" + text);
		try
		{
			try
			{
				if (!mutex.WaitOne(1500))
				{
					throw new IOException("唤醒记录正忙");
				}
			}
			catch (AbandonedMutexException)
			{
			}
			return new Held(mutex);
		}
		catch
		{
			mutex.Dispose();
			throw;
		}
	}

	public WakeBook Load()
	{
		check(file);
		using FileStream? fileStream = Open();
		if (fileStream == null)
		{
			return WakeBook.Empty();
		}
		if (fileStream.Length > 524288)
		{
			throw new InvalidDataException("唤醒记录超长");
		}
		using MemoryStream memoryStream = new MemoryStream();
		fileStream.CopyTo(memoryStream);
		WakeBook wakeBook = JsonSerializer.Deserialize<WakeBook>(unseal(memoryStream.ToArray())) ?? throw new InvalidDataException();
		if (wakeBook.Version != 2 || wakeBook.Generation < 0 || wakeBook.Active == null || wakeBook.History == null || wakeBook.Active.Count > 128 || wakeBook.History.Count > 128 || wakeBook.Active.Any(delegate(WakeEntry x)
		{
			bool flag = x == null || string.IsNullOrWhiteSpace(x.Id) || x.Id.Length > 1024 || string.IsNullOrWhiteSpace(x.DeviceId) || string.IsNullOrWhiteSpace(x.Label) || !x.Original || x.Target;
			if (!flag)
			{
				string? stage = x?.Stage;
				flag = (!(stage == "verified") && !(stage == "pending")) || 1 == 0;
			}
			return flag;
		}) || wakeBook.History.Any((WakeLog x) => x == null) || wakeBook.Active.Select((WakeEntry e) => e.Id).Distinct<string>(StringComparer.OrdinalIgnoreCase).Count() != wakeBook.Active.Count)
		{
			throw new InvalidDataException();
		}
		return wakeBook;
	}

	private FileStream? Open()
	{
		try
		{
			return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
		}
		catch (FileNotFoundException)
		{
			return null;
		}
		catch (DirectoryNotFoundException)
		{
			return null;
		}
	}

	public void Save(WakeBook b)
	{
		check(file);
		Directory.CreateDirectory(Path.GetDirectoryName(file) ?? throw new IOException("Missing path component."));
		check(file);
		string text = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
		try
		{
			using (FileStream fileStream = new FileStream(text, FileMode.CreateNew, FileAccess.Write, FileShare.None))
			{
				fileStream.Write(seal(JsonSerializer.SerializeToUtf8Bytes(b)));
				fileStream.Flush(flushToDisk: true);
			}
			check(text);
			File.Move(text, file, overwrite: true);
		}
		finally
		{
			if (File.Exists(text))
			{
				File.Delete(text);
			}
		}
	}
}
