namespace MaxTool.Core.Services;

public interface IPagingStore
{
	long FreeBytes { get; }

	string SystemDrive { get; }

	string[] Read();

	void Backup(string[] before);

	void Write(string[] after);
}
