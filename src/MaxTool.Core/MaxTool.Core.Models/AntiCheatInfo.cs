using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class AntiCheatInfo
{
	private List<string> _systems = new List<string>();

	private AntiCheatRiskLevel _risk;

	private bool _present;

	public List<string> DetectedSystems
	{
		get
		{
			return _systems;
		}
		set
		{
			_systems = value;
		}
	}

	public AntiCheatRiskLevel RiskLevel
	{
		get
		{
			return _risk;
		}
		set
		{
			_risk = value;
		}
	}

	public bool ScanAttempted { get; set; }

	public bool ScanReadLimited { get; set; }

	public bool HasAntiCheat
	{
		get
		{
			return _present;
		}
		set
		{
			_present = value;
		}
	}

	public string Summary
	{
		get
		{
			if (DetectedSystems.Count == 0)
			{
				if (ScanAttempted)
				{
					if (!ScanReadLimited)
					{
						return "可读范围内未发现已知标记，不代表可安全操作";
					}
					return "部分目录不可读，风险状态待核验";
				}
				return "尚无有效检查记录";
			}
			return "检测到反作弊: " + string.Join(", ", DetectedSystems);
		}
	}
}
