using System;

namespace MaxTool.Core.Models;

public sealed class InjectionStatus
{
	private DateTimeOffset? _attemptedAt;

	private string? _preset;

	private bool _fakenvapi;

	private OptiScalerConfig? _config;

	private string? _proxy;

	private bool _done;

	private string? _snippet;

	private bool _patcher;

	private string? _scalerVersion;

	private string _source = "none";

	public DateTimeOffset? InjectedAtUtc
	{
		get
		{
			return _attemptedAt;
		}
		set
		{
			_attemptedAt = value;
		}
	}

	public string? PresetId
	{
		get
		{
			return _preset;
		}
		set
		{
			_preset = value;
		}
	}

	public bool HasFakenvapi
	{
		get
		{
			return _fakenvapi;
		}
		set
		{
			_fakenvapi = value;
		}
	}

	public OptiScalerConfig? AppliedConfig
	{
		get
		{
			return _config;
		}
		set
		{
			_config = value;
		}
	}

	public string? ProxyDllName
	{
		get
		{
			return _proxy;
		}
		set
		{
			_proxy = value;
		}
	}

	public bool IsInjected
	{
		get
		{
			return _done;
		}
		set
		{
			_done = value;
		}
	}

	public string? LastLogSnippet
	{
		get
		{
			return _snippet;
		}
		set
		{
			_snippet = value;
		}
	}

	public bool HasOptiPatcher
	{
		get
		{
			return _patcher;
		}
		set
		{
			_patcher = value;
		}
	}

	public string? OptiScalerVersion
	{
		get
		{
			return _scalerVersion;
		}
		set
		{
			_scalerVersion = value;
		}
	}

	public string InjectionSource
	{
		get
		{
			return _source;
		}
		set
		{
			_source = value;
		}
	}
}
