namespace MaxTool.Core.Services;

public sealed record SleepSupport(bool? S3Supported, bool? S4Supported, bool? HibernateFilePresent)
{
	public bool CanSuggestManualHibernate
	{
		get
		{
			if (S4Supported.GetValueOrDefault())
			{
				return HibernateFilePresent.GetValueOrDefault();
			}
			return false;
		}
	}
}
