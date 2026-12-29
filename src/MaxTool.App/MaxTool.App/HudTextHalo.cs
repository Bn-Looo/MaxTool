using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MaxTool.App;

public sealed class HudTextHalo : Decorator
{
	private bool enabled;

	private static readonly (double X, double Y)[] Offsets = new(double, double)[4]
	{
		(-1.0, 0.0),
		(1.0, 0.0),
		(0.0, -1.0),
		(0.0, 1.0)
	};

	public bool HaloEnabled
	{
		get
		{
			return enabled;
		}
		set
		{
			if (value != enabled)
			{
				enabled = value;
				InvalidateVisual();
			}
		}
	}

	protected override void OnRender(DrawingContext dc)
	{
		base.OnRender(dc);
		if (enabled && Child != null && Child.Visibility == Visibility.Visible && !(base.ActualWidth <= 0.0) && !(base.ActualHeight <= 0.0))
		{
			Rect rect = new Rect(0.0, 0.0, base.ActualWidth, base.ActualHeight);
			VisualBrush opacityMask = new VisualBrush(Child)
			{
				AutoLayoutContent = false,
				Stretch = Stretch.Fill,
				AlignmentX = AlignmentX.Left,
				AlignmentY = AlignmentY.Top,
				ViewboxUnits = BrushMappingMode.Absolute,
				Viewbox = rect
			};
			(double, double)[] offsets = Offsets;
			for (int i = 0; i < offsets.Length; i++)
			{
				var (offsetX, offsetY) = offsets[i];
				dc.PushTransform(new TranslateTransform(offsetX, offsetY));
				dc.PushOpacityMask(opacityMask);
				dc.DrawRectangle(Brushes.Black, null, rect);
				dc.Pop();
				dc.Pop();
			}
		}
	}
}
