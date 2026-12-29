using System;

namespace MaxTool.Core.Services;

public interface IPowerSchemeBackend
{
	Guid GetActiveScheme();

	bool TryReadAcDcValues(Guid scheme, Guid subGroup, Guid setting, out uint acValue, out uint dcValue);

	bool TryWriteAcDcValues(Guid scheme, Guid subGroup, Guid setting, uint acValue, uint dcValue);

	bool ActivateScheme(Guid scheme);

	bool TryGetOverlayScheme(out Guid overlayScheme);

	bool TrySetOverlayScheme(Guid overlayScheme);
}
