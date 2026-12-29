using System.Collections.Generic;

namespace MaxTool.Core.Models;

public sealed class UpscalerCapabilities
{
	private bool _fsr;

	private List<string> _libraries = new List<string>();

	private bool _streamline;

	private bool _xess;

	private bool _dlss;

	private bool _dlssG;

	private bool _xefg;

	private bool _fsrfg;

	public bool HasFsr
	{
		get
		{
			return _fsr;
		}
		set
		{
			_fsr = value;
		}
	}

	public List<string> DetectedDlls
	{
		get
		{
			return _libraries;
		}
		set
		{
			_libraries = value;
		}
	}

	public bool HasStreamline
	{
		get
		{
			return _streamline;
		}
		set
		{
			_streamline = value;
		}
	}

	public bool HasXeSs
	{
		get
		{
			return _xess;
		}
		set
		{
			_xess = value;
		}
	}

	public bool HasDlss
	{
		get
		{
			return _dlss;
		}
		set
		{
			_dlss = value;
		}
	}

	public bool HasDlssG
	{
		get
		{
			return _dlssG;
		}
		set
		{
			_dlssG = value;
		}
	}

	public bool HasXeFg
	{
		get
		{
			return _xefg;
		}
		set
		{
			_xefg = value;
		}
	}

	public bool HasFsrFg
	{
		get
		{
			return _fsrfg;
		}
		set
		{
			_fsrfg = value;
		}
	}

	public bool HasAnyUpscaler
	{
		get
		{
			if (HasDlss || HasDlssG || HasXeSs || HasFsr || HasStreamline || HasXeFg || HasFsrFg)
			{
				return true;
			}
			return DetectedDlls.Count > 0;
		}
	}
}
