#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

// This namespace holds Drawing tools in this folder and is required. Do not change it.
namespace NinjaTrader.NinjaScript.DrawingTools
{
	/// <summary>How the Manual Volume Profile shows who was more aggressive at each price.</summary>
	public enum ManualProfileDeltaMode
	{
		/// <summary>Plain volume histogram, Value Area rows highlighted.</summary>
		Off,
		/// <summary>Each row split into its sell (left) and buy (right) volume.</summary>
		SplitBars,
		/// <summary>Plain volume histogram plus a net delta column on the right side of the range.</summary>
		DeltaColumn
	}

	/// <summary>
	/// A hand-drawn (fixed range) volume profile. Click a start and an end point on the chart; every
	/// trade between those two times is bucketed by price into a horizontal histogram drawn inside
	/// the selected range, with the Point of Control (highest volume price) and the Value Area (the
	/// price band holding the configured share of the volume, 70% by default) highlighted.
	/// Each trade is also classified as aggressive buying (hit the ask) or aggressive selling (hit
	/// the bid), so the profile can show delta - which side was stronger at each price.
	/// By default the profile is built from 1-tick historical data for accuracy, loaded once per
	/// range. While an anchor is being placed or dragged, when tick data is disabled or unavailable,
	/// and for bars that form after the tick data was loaded, each bar's volume is spread evenly
	/// across its high-low range instead (and split into buy/sell by where the bar closed within
	/// its range) - instant, but approximate.
	/// </summary>
	public class ManualVolumeProfile : DrawingTool
	{
		private const int	cursorSensitivity		= 15;
		private const float	labelMargin				= 4f;
		private const float	deltaColumnFraction		= 0.25f;

		/// <summary>Buy and sell volume traded at one price level.</summary>
		private struct LevelVolume
		{
			public double Buy;
			public double Sell;
		}

		private ChartAnchor		editingAnchor;

		// on-chart BOX button (toggles ShowPlaceholder), only present while the profile is selected
		private const float			toggleButtonWidth	= 34f;
		private const float			toggleButtonHeight	= 16f;
		private SharpDX.RectangleF	toggleButtonRect;
		private bool				hasToggleButton;

		private volatile bool	isTerminated;

		// 1-tick data for the last requested range, keyed by price in ticks (price / tick size)
		private readonly object					tickDataLock = new();
		private Dictionary<long, LevelVolume>	tickVolumes;
		private string							tickAnchorKey;
		private DateTime						tickFrom = DateTime.MinValue;
		private DateTime						tickTo   = DateTime.MinValue;
		private int								tickDataVersion;
		private bool							tickRequestPending;
		private BarsRequest						tickRequest;

		// bar-approximated volumes, cached until the bars they were built from change
		private Dictionary<long, LevelVolume>	approxVolumes;
		private string							approxCacheKey;

		// derived profile, rebuilt only when its source data or settings change
		private double[]	rowVolumes;
		private double[]	rowBuy;
		private double[]	rowSell;
		private long		firstRow;
		private int			effectiveTicksPerRow = 1;
		private double		profileTickSize;
		private int			pocRowIndex			= -1;
		private int			valueAreaLowIndex	= -1;
		private int			valueAreaHighIndex	= -1;
		private double		totalVolume;
		private double		totalBuy;
		private double		totalSell;
		private double		maxRowVolume;
		private double		maxAbsRowDelta;
		private bool		usingTickData;
		private string		profileCacheKey;

		private SharpDX.DirectWrite.TextFormat	labelFormat;
		private readonly DeviceBrush			profileDeviceBrush		= new();
		private readonly DeviceBrush			valueAreaDeviceBrush	= new();
		private readonly DeviceBrush			buyDeviceBrush			= new();
		private readonly DeviceBrush			sellDeviceBrush			= new();
		private readonly DeviceBrush			textDeviceBrush			= new();
		private readonly DeviceBrush			buyTextDeviceBrush		= new();
		private readonly DeviceBrush			sellTextDeviceBrush		= new();
		private readonly DeviceBrush			deltaColumnBuyDeviceBrush	= new();
		private readonly DeviceBrush			deltaColumnSellDeviceBrush	= new();

		public override IEnumerable<ChartAnchor> Anchors => new[] { StartAnchor, EndAnchor };

		[Display(Order = 1)]
		public ChartAnchor	StartAnchor	{ get; set; }
		[Display(Order = 2)]
		public ChartAnchor	EndAnchor	{ get; set; }

		public override object Icon => Icons.DrawRegionHighlightX;

		#region Properties

		[NinjaScriptProperty]
		[Display(Name = "Use Tick Data", GroupName = "1. Profile", Order = 1, Description = "Builds the profile from 1-tick historical data (accurate). When off, each chart bar's volume is spread evenly across its high-low range (approximate).")]
		public bool UseTickData { get; set; }

		[Range(1, 365)]
		[NinjaScriptProperty]
		[Display(Name = "Max Tick Data Days", GroupName = "1. Profile", Order = 2, Description = "Ranges longer than this use the bar approximation instead of loading tick data, to keep loading time and memory reasonable.")]
		public int MaxTickDataDays { get; set; }

		[Range(1, int.MaxValue)]
		[NinjaScriptProperty]
		[Display(Name = "Ticks Per Row", GroupName = "1. Profile", Order = 3, Description = "Minimum number of price ticks grouped into each histogram row.")]
		public int TicksPerRow { get; set; }

		[Range(10, 2000)]
		[NinjaScriptProperty]
		[Display(Name = "Max Rows", GroupName = "1. Profile", Order = 4, Description = "Upper limit on the number of rows. If the range spans more ticks than Ticks Per Row x Max Rows, rows are widened automatically so the histogram stays readable.")]
		public int MaxRows { get; set; }

		[Range(1, 100)]
		[NinjaScriptProperty]
		[Display(Name = "Value Area (%)", GroupName = "1. Profile", Order = 5, Description = "Share of the total volume the Value Area must contain, grown outward from the Point of Control.")]
		public double ValueAreaPercent { get; set; }

		[Range(5, 100)]
		[NinjaScriptProperty]
		[Display(Name = "Histogram Width (%)", GroupName = "1. Profile", Order = 6, Description = "Width of the longest row as a percentage of the selected range's width.")]
		public int WidthPercent { get; set; }

		[NinjaScriptProperty]
		[Display(Name = "Delta Display", GroupName = "1. Profile", Order = 7, Description = "SplitBars: each row shows its sell volume (left) and buy volume (right). DeltaColumn: a net delta column on the right of the range (green = buyers stronger, red = sellers stronger). Off: volume only.")]
		public ManualProfileDeltaMode DeltaDisplay { get; set; }

		[Display(Name = "Show Value Area Lines", GroupName = "2. Display", Order = 1)]
		public bool ShowValueAreaLines { get; set; }

		[Display(Name = "Extend POC Right", GroupName = "2. Display", Order = 2, Description = "Extends the Point of Control line to the right edge of the chart.")]
		public bool ExtendPocRight { get; set; }

		[Display(Name = "Extend Value Area Right", GroupName = "2. Display", Order = 3, Description = "Extends the VAH and VAL lines to the right edge of the chart.")]
		public bool ExtendValueAreaRight { get; set; }

		[Display(Name = "Show Labels", GroupName = "2. Display", Order = 4, Description = "Shows the POC, VAH and VAL tags with their prices. The volume and delta header at the top is always shown.")]
		public bool ShowLabels { get; set; }

		[Display(Name = "Show Range Box", GroupName = "2. Display", Order = 5)]
		public bool ShowRangeBox { get; set; }

		[Display(Name = "Show Placeholder", GroupName = "2. Display", Order = 6, Description = "Range box outline and the delta column center line. Can also be toggled with the BOX button at the top-right corner of the selected profile.")]
		public bool ShowPlaceholder { get; set; }

		[XmlIgnore]
		[Display(Name = "Profile", GroupName = "3. Colors", Order = 1)]
		public Brush ProfileBrush { get; set; }
		[Browsable(false)]
		public string ProfileBrushSerialize
		{
			get => Serialize.BrushToString(ProfileBrush);
			set => ProfileBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Value Area", GroupName = "3. Colors", Order = 2)]
		public Brush ValueAreaBrush { get; set; }
		[Browsable(false)]
		public string ValueAreaBrushSerialize
		{
			get => Serialize.BrushToString(ValueAreaBrush);
			set => ValueAreaBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Buy Volume", GroupName = "3. Colors", Order = 3, Description = "SplitBars histogram only.")]
		public Brush BuyBrush { get; set; }
		[Browsable(false)]
		public string BuyBrushSerialize
		{
			get => Serialize.BrushToString(BuyBrush);
			set => BuyBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Sell Volume", GroupName = "3. Colors", Order = 4, Description = "SplitBars histogram only.")]
		public Brush SellBrush { get; set; }
		[Browsable(false)]
		public string SellBrushSerialize
		{
			get => Serialize.BrushToString(SellBrush);
			set => SellBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Delta Column Buy", GroupName = "3. Colors", Order = 5, Description = "DeltaColumn bars where buyers were stronger.")]
		public Brush DeltaColumnBuyBrush { get; set; }
		[Browsable(false)]
		public string DeltaColumnBuyBrushSerialize
		{
			get => Serialize.BrushToString(DeltaColumnBuyBrush);
			set => DeltaColumnBuyBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Delta Column Sell", GroupName = "3. Colors", Order = 6, Description = "DeltaColumn bars where sellers were stronger.")]
		public Brush DeltaColumnSellBrush { get; set; }
		[Browsable(false)]
		public string DeltaColumnSellBrushSerialize
		{
			get => Serialize.BrushToString(DeltaColumnSellBrush);
			set => DeltaColumnSellBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Delta Label Buy", GroupName = "3. Colors", Order = 7, Description = "Delta figure in the top header when buyers were stronger.")]
		public Brush DeltaTextBuyBrush { get; set; }
		[Browsable(false)]
		public string DeltaTextBuyBrushSerialize
		{
			get => Serialize.BrushToString(DeltaTextBuyBrush);
			set => DeltaTextBuyBrush = Serialize.StringToBrush(value);
		}

		[XmlIgnore]
		[Display(Name = "Delta Label Sell", GroupName = "3. Colors", Order = 8, Description = "Delta figure in the top header when sellers were stronger.")]
		public Brush DeltaTextSellBrush { get; set; }
		[Browsable(false)]
		public string DeltaTextSellBrushSerialize
		{
			get => Serialize.BrushToString(DeltaTextSellBrush);
			set => DeltaTextSellBrush = Serialize.StringToBrush(value);
		}

		[Display(Name = "POC Line", GroupName = "3. Colors", Order = 9)]
		public Stroke PocStroke { get; set; }

		[Display(Name = "Value Area Lines", GroupName = "3. Colors", Order = 10)]
		public Stroke ValueAreaStroke { get; set; }

		[Display(Name = "Range Box", GroupName = "3. Colors", Order = 11)]
		public Stroke RangeBoxStroke { get; set; }

		#endregion

		protected override void Dispose(bool disposing)
		{
			base.Dispose(disposing);
			isTerminated = true;
			try
			{
				BarsRequest pending;
				lock (tickDataLock)
				{
					pending		= tickRequest;
					tickRequest	= null;
				}
				pending?.Dispose();

				labelFormat?.Dispose();
				labelFormat = null;
				// this triggers native brush disposes
				profileDeviceBrush.RenderTarget		= null;
				valueAreaDeviceBrush.RenderTarget	= null;
				buyDeviceBrush.RenderTarget			= null;
				sellDeviceBrush.RenderTarget		= null;
				textDeviceBrush.RenderTarget		= null;
				buyTextDeviceBrush.RenderTarget		= null;
				sellTextDeviceBrush.RenderTarget	= null;
				deltaColumnBuyDeviceBrush.RenderTarget	= null;
				deltaColumnSellDeviceBrush.RenderTarget	= null;
			}
			catch { }
			finally
			{
				PocStroke		= null;
				ValueAreaStroke	= null;
				RangeBoxStroke	= null;
			}
		}

		#region Interaction

		/// <summary>What part of the tool a screen point falls on, used by both GetCursor and OnMouseDown.</summary>
		private enum HitZone { None, Start, End, Body }

		private HitZone HitTest(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			ChartAnchor closest = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
			if (closest == StartAnchor)	return HitZone.Start;
			if (closest == EndAnchor)	return HitZone.End;

			SharpDX.RectangleF box = GetProfileBox(chartControl, chartPanel, chartScale);
			return point.X >= box.Left && point.X <= box.Right && point.Y >= box.Top && point.Y <= box.Bottom ? HitZone.Body : HitZone.None;
		}

		public override Cursor GetCursor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			if (hasToggleButton && IsSelected && DrawingState == DrawingState.Normal && RectContains(toggleButtonRect, point))
				return Cursors.Hand;

			switch (DrawingState)
			{
				case DrawingState.Building:	return Cursors.Pen;
				case DrawingState.Moving:		return IsLocked ? Cursors.No : Cursors.SizeAll;
				case DrawingState.Editing:		return IsLocked ? Cursors.No : Cursors.SizeWE;
				default:
					return HitTest(chartControl, chartPanel, chartScale, point) switch
					{
						HitZone.Start	=> IsLocked ? Cursors.Arrow : Cursors.SizeWE,
						HitZone.End		=> IsLocked ? Cursors.Arrow : Cursors.SizeWE,
						HitZone.Body	=> IsLocked ? Cursors.Arrow : Cursors.SizeAll,
						_				=> null
					};
			}
		}

		public override Point[] GetSelectionPoints(ChartControl chartControl, ChartScale chartScale)
		{
			ChartPanel chartPanel = chartControl.ChartPanels[chartScale.PanelIndex];
			return new[]
			{
				StartAnchor.GetPoint(chartControl, chartPanel, chartScale),
				EndAnchor.GetPoint(chartControl, chartPanel, chartScale)
			};
		}

		public override bool IsVisibleOnChart(ChartControl chartControl, ChartScale chartScale, DateTime firstTimeOnChart, DateTime lastTimeOnChart)
		{
			if (DrawingState == DrawingState.Building)
				return true;

			DateTime start	= StartAnchor.Time <= EndAnchor.Time ? StartAnchor.Time : EndAnchor.Time;
			DateTime end	= StartAnchor.Time <= EndAnchor.Time ? EndAnchor.Time : StartAnchor.Time;
			return start <= lastTimeOnChart && (end >= firstTimeOnChart || ExtendPocRight || (ExtendValueAreaRight && ShowValueAreaLines));
		}

		public override void OnCalculateMinMax()
		{
			// It is important to set MinValue and MaxValue to the min/max Y values your drawing tool uses if you want it to support auto scale
			MinValue = double.MaxValue;
			MaxValue = double.MinValue;

			if (!IsVisible)
				return;

			if (rowVolumes != null)
			{
				MinValue = RowBottomEdge(0);
				MaxValue = RowTopEdge(rowVolumes.Length - 1);
			}
			else if (Anchors.Any(a => !a.IsEditing))
				foreach (ChartAnchor anchor in Anchors)
				{
					MinValue = Math.Min(anchor.Price, MinValue);
					MaxValue = Math.Max(anchor.Price, MaxValue);
				}
		}

		public override void OnMouseDown(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			switch (DrawingState)
			{
				case DrawingState.Building:
					if (StartAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(StartAnchor);
						// give the end anchor something to start with so we don't render it with bad values right away
						dataPoint.CopyDataValues(EndAnchor);
						StartAnchor.IsEditing = false;
					}
					else if (EndAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(EndAnchor);
						EndAnchor.IsEditing = false;
					}

					if (!StartAnchor.IsEditing && !EndAnchor.IsEditing)
					{
						DrawingState = DrawingState.Normal;
						IsSelected	 = false;
					}
					break;

				case DrawingState.Normal:
					Point	point	= dataPoint.GetPoint(chartControl, chartPanel, chartScale);

					// the BOX button toggles the placeholder without starting a move or changing the selection
					if (hasToggleButton && IsSelected && RectContains(toggleButtonRect, point))
					{
						ShowPlaceholder = !ShowPlaceholder;
						chartControl.InvalidateVisual();
						return;
					}

					HitZone	hit		= HitTest(chartControl, chartPanel, chartScale, point);

					editingAnchor = hit switch
					{
						HitZone.Start	=> StartAnchor,
						HitZone.End		=> EndAnchor,
						_				=> null
					};

					if (editingAnchor != null)
					{
						editingAnchor.IsEditing = true;
						DrawingState = DrawingState.Editing;
					}
					else if (hit == HitZone.Body)
						DrawingState = DrawingState.Moving;
					else
						IsSelected = false; // missed
					break;
			}
		}

		public override void OnMouseMove(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (IsLocked && DrawingState != DrawingState.Building || !IsVisible)
				return;

			if (DrawingState == DrawingState.Building)
			{
				if (StartAnchor.IsEditing)
					dataPoint.CopyDataValues(StartAnchor);
				else if (EndAnchor.IsEditing)
					dataPoint.CopyDataValues(EndAnchor);
			}
			else if (DrawingState == DrawingState.Editing && editingAnchor != null)
				dataPoint.CopyDataValues(editingAnchor);
			else if (DrawingState == DrawingState.Moving)
				foreach (ChartAnchor anchor in Anchors)
					anchor.MoveAnchor(InitialMouseDownAnchor, dataPoint, chartControl, chartPanel, chartScale, this);
		}

		public override void OnMouseUp(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (DrawingState == DrawingState.Building)
				return;

			if (DrawingState == DrawingState.Editing || DrawingState == DrawingState.Moving)
				DrawingState = DrawingState.Normal;

			if (editingAnchor != null)
				editingAnchor.IsEditing = false;
			editingAnchor = null;
		}

		#endregion

		#region Rendering

		public override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			if (!IsVisible || Anchors.All(a => a.IsEditing))
				return;

			ChartBars	chartBars	= GetAttachedToChartBars();
			Bars		bars		= chartBars?.Bars;
			if (bars == null || bars.Count == 0 || bars.Instrument?.MasterInstrument == null)
				return;

			MasterInstrument	masterInstrument	= bars.Instrument.MasterInstrument;
			ChartPanel			chartPanel			= chartControl.ChartPanels[PanelIndex];

			DateTime	rangeStart	= StartAnchor.Time <= EndAnchor.Time ? StartAnchor.Time : EndAnchor.Time;
			DateTime	rangeEnd	= StartAnchor.Time <= EndAnchor.Time ? EndAnchor.Time : StartAnchor.Time;
			int			firstIndex	= FirstIndexAtOrAfter(bars, rangeStart);
			int			lastIndex	= LastIndexAtOrBefore(bars, rangeEnd);

			// while an anchor is being placed or dragged, the instant bar approximation is shown as a
			// live preview; the accurate tick-based profile is loaded once the range settles
			bool	isInteracting	= DrawingState != DrawingState.Normal;
			bool	preferTickData	= UseTickData && !isInteracting;
			string	status			= null;

			if (firstIndex <= lastIndex)
			{
				// identifies the user's range: new bars forming at the right edge don't change it, so
				// they don't trigger a fresh tick download - they're filled in by the approximation
				string anchorKey = rangeStart.Ticks + "|" + rangeEnd.Ticks;
				GetTickWindow(bars, firstIndex, lastIndex, out DateTime tickWindowFrom, out DateTime tickWindowTo);

				if (preferTickData)
					status = EnsureTickData(chartControl, bars, tickWindowFrom, tickWindowTo, anchorKey);

				RebuildProfile(bars, firstIndex, lastIndex, tickWindowFrom, anchorKey, preferTickData);
			}
			else
			{
				ClearProfile();
				profileCacheKey = null;
			}

			SharpDX.RectangleF box = GetProfileBox(chartControl, chartPanel, chartScale);

			RenderTarget.AntialiasMode		= SharpDX.Direct2D1.AntialiasMode.PerPrimitive;
			PocStroke.RenderTarget			= RenderTarget;
			ValueAreaStroke.RenderTarget	= RenderTarget;
			RangeBoxStroke.RenderTarget		= RenderTarget;

			// hit testing: fill the whole range so clicking anywhere on the profile selects it
			if (IsInHitTest)
			{
				RenderTarget.FillRectangle(box, chartControl.SelectionBrush);
				return;
			}

			hasToggleButton = false;

			textDeviceBrush.RenderTarget	= RenderTarget;
			textDeviceBrush.Brush			= Application.Current.FindResource("ChartControl.DataBoxForeground") as Brush ?? Brushes.White;

			if ((ShowRangeBox && ShowPlaceholder) || rowVolumes == null)
				RenderTarget.DrawRectangle(box, RangeBoxStroke.BrushDX, RangeBoxStroke.Width, RangeBoxStroke.StrokeStyle);

			if (rowVolumes == null)
			{
				DrawLabel(chartControl, status ?? "No volume in range", box.Left, box.Top, LabelAnchor.Above, textDeviceBrush.BrushDX);
				DrawToggleButton(box);
				return;
			}

			profileDeviceBrush.RenderTarget		= RenderTarget;
			profileDeviceBrush.Brush			= ProfileBrush;
			valueAreaDeviceBrush.RenderTarget	= RenderTarget;
			valueAreaDeviceBrush.Brush			= ValueAreaBrush;
			buyDeviceBrush.RenderTarget			= RenderTarget;
			buyDeviceBrush.Brush				= BuyBrush;
			sellDeviceBrush.RenderTarget		= RenderTarget;
			sellDeviceBrush.Brush				= SellBrush;
			deltaColumnBuyDeviceBrush.RenderTarget	= RenderTarget;
			deltaColumnBuyDeviceBrush.Brush			= DeltaColumnBuyBrush;
			deltaColumnSellDeviceBrush.RenderTarget	= RenderTarget;
			deltaColumnSellDeviceBrush.Brush		= DeltaColumnSellBrush;
			buyTextDeviceBrush.RenderTarget		= RenderTarget;
			buyTextDeviceBrush.Brush			= DeltaTextBuyBrush;
			sellTextDeviceBrush.RenderTarget	= RenderTarget;
			sellTextDeviceBrush.Brush			= DeltaTextSellBrush;

			// --- histogram (+ optional net delta column on the right side of the range) ---
			bool	splitBars		= DeltaDisplay == ManualProfileDeltaMode.SplitBars;
			bool	deltaColumn		= DeltaDisplay == ManualProfileDeltaMode.DeltaColumn && maxAbsRowDelta > 0;
			float	maxWidth		= box.Width * WidthPercent / 100f;
			float	columnCenterX	= box.Right - box.Width * deltaColumnFraction / 2f;
			float	columnHalfWidth	= Math.Max(box.Width * deltaColumnFraction / 2f - 2f, 1f);

			if (deltaColumn && ShowPlaceholder)
				RenderTarget.DrawLine(new SharpDX.Vector2(columnCenterX, box.Top), new SharpDX.Vector2(columnCenterX, box.Bottom),
					RangeBoxStroke.BrushDX, RangeBoxStroke.Width, RangeBoxStroke.StrokeStyle);

			for (int i = 0; i < rowVolumes.Length; i++)
			{
				if (rowVolumes[i] <= 0)
					continue;

				float rowTop	= chartScale.GetYByValue(RowTopEdge(i));
				float rowBottom	= chartScale.GetYByValue(RowBottomEdge(i));
				float height	= rowBottom - rowTop;
				// leave a hairline gap between rows once they're tall enough to afford it
				if (height > 3f)
				{
					rowTop += 0.5f;
					height -= 1f;
				}
				height = Math.Max(height, 1f);

				if (splitBars)
				{
					float sellWidth	= (float)(rowSell[i] / maxRowVolume * maxWidth);
					float buyWidth	= (float)(rowBuy[i]  / maxRowVolume * maxWidth);
					if (sellWidth > 0 && sellDeviceBrush.BrushDX != null)
						RenderTarget.FillRectangle(new SharpDX.RectangleF(box.Left, rowTop, sellWidth, height), sellDeviceBrush.BrushDX);
					if (buyWidth > 0 && buyDeviceBrush.BrushDX != null)
						RenderTarget.FillRectangle(new SharpDX.RectangleF(box.Left + sellWidth, rowTop, buyWidth, height), buyDeviceBrush.BrushDX);
				}
				else
				{
					float width = (float)(rowVolumes[i] / maxRowVolume * maxWidth);
					SharpDX.Direct2D1.Brush fill = i >= valueAreaLowIndex && i <= valueAreaHighIndex
						? valueAreaDeviceBrush.BrushDX
						: profileDeviceBrush.BrushDX;
					if (fill != null)
						RenderTarget.FillRectangle(new SharpDX.RectangleF(box.Left, rowTop, Math.Max(width, 1f), height), fill);
				}

				if (deltaColumn)
				{
					double delta = rowBuy[i] - rowSell[i];
					if (delta != 0)
					{
						float deltaWidth = (float)(Math.Abs(delta) / maxAbsRowDelta * columnHalfWidth);
						SharpDX.Direct2D1.Brush deltaFill = delta > 0 ? deltaColumnBuyDeviceBrush.BrushDX : deltaColumnSellDeviceBrush.BrushDX;
						if (deltaFill != null)
							RenderTarget.FillRectangle(new SharpDX.RectangleF(delta > 0 ? columnCenterX : columnCenterX - deltaWidth, rowTop, Math.Max(deltaWidth, 1f), height), deltaFill);
					}
				}
			}

			// --- POC / Value Area lines ---
			double	pocPrice	= RowCenterPrice(pocRowIndex);
			double	vahPrice	= RowTopTickPrice(valueAreaHighIndex);
			double	valPrice	= RowBottomTickPrice(valueAreaLowIndex);
			float	pocY		= chartScale.GetYByValue(pocPrice);
			float	vahY		= chartScale.GetYByValue(vahPrice);
			float	valY		= chartScale.GetYByValue(valPrice);
			float	chartRight	= chartPanel.X + chartPanel.W;
			float	pocEndX		= ExtendPocRight ? chartRight : box.Right;
			float	vaEndX		= ExtendValueAreaRight ? chartRight : box.Right;

			RenderTarget.DrawLine(new SharpDX.Vector2(box.Left, pocY), new SharpDX.Vector2(pocEndX, pocY), PocStroke.BrushDX, PocStroke.Width, PocStroke.StrokeStyle);

			if (ShowValueAreaLines)
			{
				RenderTarget.DrawLine(new SharpDX.Vector2(box.Left, vahY), new SharpDX.Vector2(vaEndX, vahY), ValueAreaStroke.BrushDX, ValueAreaStroke.Width, ValueAreaStroke.StrokeStyle);
				RenderTarget.DrawLine(new SharpDX.Vector2(box.Left, valY), new SharpDX.Vector2(vaEndX, valY), ValueAreaStroke.BrushDX, ValueAreaStroke.Width, ValueAreaStroke.StrokeStyle);
			}

			// --- labels ---
			if (ShowLabels)
			{
				// an extended line keeps its label in view once the profile itself has scrolled off to the left
				float labelX		= box.Right + labelMargin;
				float leftmostX		= chartPanel.X + labelMargin;
				float pocLabelX		= ExtendPocRight ? Math.Max(labelX, leftmostX) : labelX;
				float vaLabelX		= ExtendValueAreaRight ? Math.Max(labelX, leftmostX) : labelX;

				DrawLabel(chartControl, "POC " + masterInstrument.FormatPrice(pocPrice), pocLabelX, pocY, LabelAnchor.Centered, PocStroke.BrushDX);
				if (ShowValueAreaLines)
				{
					DrawLabel(chartControl, "VAH " + masterInstrument.FormatPrice(vahPrice), vaLabelX, vahY, LabelAnchor.Centered, ValueAreaStroke.BrushDX);
					DrawLabel(chartControl, "VAL " + masterInstrument.FormatPrice(valPrice), vaLabelX, valY, LabelAnchor.Centered, ValueAreaStroke.BrushDX);
				}
			}

			float headerX = box.Left;
			headerX += DrawLabel(chartControl, "Vol " + totalVolume.ToString("N0") + (usingTickData ? string.Empty : " (approx.)"),
				headerX, box.Top, LabelAnchor.Above, textDeviceBrush.BrushDX) + 10f;

			if (DeltaDisplay != ManualProfileDeltaMode.Off)
			{
				double	delta		= totalBuy - totalSell;
				double	buyPercent	= totalVolume > 0 ? totalBuy / totalVolume * 100.0 : 50.0;
				string	deltaText	= "Delta " + delta.ToString("+#,0;-#,0;0") + " (" + buyPercent.ToString("0") + "% buy)";
				headerX += DrawLabel(chartControl, deltaText, headerX, box.Top, LabelAnchor.Above, delta >= 0 ? buyTextDeviceBrush.BrushDX : sellTextDeviceBrush.BrushDX) + 10f;
			}

			if (status != null)
				DrawLabel(chartControl, "- " + status, headerX, box.Top, LabelAnchor.Above, textDeviceBrush.BrushDX);

			DrawToggleButton(box);
		}

		/// <summary>Draws the BOX button inside the top-right corner of the selected profile and remembers its rectangle for mouse handling.</summary>
		private void DrawToggleButton(SharpDX.RectangleF box)
		{
			if (!IsSelected || DrawingState != DrawingState.Normal || box.Width < 40f || box.Height < 20f)
				return;

			toggleButtonRect	= new SharpDX.RectangleF(box.Right - toggleButtonWidth - 2f, box.Top + 2f, toggleButtonWidth, toggleButtonHeight);
			hasToggleButton		= true;

			float textGray = ShowPlaceholder ? 1f : 0.55f;
			using (SharpDX.Direct2D1.SolidColorBrush backBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0.12f, 0.12f, 0.12f, 0.85f)))
			using (SharpDX.Direct2D1.SolidColorBrush borderBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0.75f, 0.75f, 0.75f, 1f)))
			using (SharpDX.Direct2D1.SolidColorBrush textBrush = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(textGray, textGray, textGray, 1f)))
			{
				RenderTarget.FillRectangle(toggleButtonRect, backBrush);
				RenderTarget.DrawRectangle(toggleButtonRect, borderBrush, 1f);

				SimpleFont font = new SimpleFont("Arial", 9) { Bold = true };
				using (SharpDX.DirectWrite.TextFormat textFormat = font.ToDirectWriteTextFormat())
				{
					textFormat.TextAlignment		= SharpDX.DirectWrite.TextAlignment.Center;
					textFormat.ParagraphAlignment	= SharpDX.DirectWrite.ParagraphAlignment.Center;
					using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, "BOX", textFormat, toggleButtonRect.Width, toggleButtonRect.Height))
						RenderTarget.DrawTextLayout(new SharpDX.Vector2(toggleButtonRect.X, toggleButtonRect.Y), layout, textBrush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				}
			}
		}

		private static bool RectContains(SharpDX.RectangleF rect, Point point)
		{
			return point.X >= rect.Left && point.X <= rect.Right && point.Y >= rect.Top && point.Y <= rect.Bottom;
		}

		private enum LabelAnchor { Centered, Above }

		/// <summary>Draws a text label and returns its width, so labels can be laid out side by side.</summary>
		private float DrawLabel(ChartControl chartControl, string text, float x, float y, LabelAnchor anchor, SharpDX.Direct2D1.Brush brush)
		{
			if (brush == null || string.IsNullOrEmpty(text))
				return 0f;

			if (labelFormat == null)
			{
				SimpleFont font				= chartControl.Properties.LabelFont ?? new SimpleFont();
				labelFormat					= font.ToDirectWriteTextFormat();
				labelFormat.TextAlignment	= SharpDX.DirectWrite.TextAlignment.Leading;
				labelFormat.WordWrapping	= SharpDX.DirectWrite.WordWrapping.NoWrap;
			}

			using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, labelFormat, 1000, 100))
			{
				float height	= layout.Metrics.Height;
				float drawY		= anchor == LabelAnchor.Centered ? y - height / 2f : y - height - 2f;
				RenderTarget.DrawTextLayout(new SharpDX.Vector2(x, drawY), layout, brush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				return layout.Metrics.Width;
			}
		}

		/// <summary>
		/// The screen rectangle the profile occupies: horizontally between the two anchors, vertically
		/// from the lowest to the highest traded price in the range (or between the anchors' own
		/// prices while there's no profile yet, so the range can still be seen and grabbed).
		/// </summary>
		private SharpDX.RectangleF GetProfileBox(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale)
		{
			Point	startPoint	= StartAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point	endPoint	= EndAnchor.GetPoint(chartControl, chartPanel, chartScale);
			float	left		= (float)Math.Min(startPoint.X, endPoint.X);
			float	right		= (float)Math.Max(startPoint.X, endPoint.X);
			if (right - left < 2f)
				right = left + 2f;

			float top, bottom;
			if (rowVolumes != null)
			{
				top		= chartScale.GetYByValue(RowTopEdge(rowVolumes.Length - 1));
				bottom	= chartScale.GetYByValue(RowBottomEdge(0));
			}
			else
			{
				top		= (float)Math.Min(startPoint.Y, endPoint.Y);
				bottom	= (float)Math.Max(startPoint.Y, endPoint.Y);
			}

			if (bottom - top < 4f)
			{
				top		-= 2f;
				bottom	+= 2f;
			}

			return new SharpDX.RectangleF(left, top, right - left, bottom - top);
		}

		#endregion

		#region Profile data

		/// <summary>
		/// The tick window to request for bars [firstIndex, lastIndex]. A bar's timestamp is its close,
		/// so the first bar's trades start right after the previous bar's timestamp. If the range
		/// reaches the chart's last bar, that bar may still be forming, so it's left out of the tick
		/// window and filled in (live) by the bar approximation instead.
		/// </summary>
		private static void GetTickWindow(Bars bars, int firstIndex, int lastIndex, out DateTime from, out DateTime to)
		{
			from = firstIndex > 0
				? bars.GetTime(firstIndex - 1)
				: bars.GetTime(firstIndex) - (bars.Count > 1 ? bars.GetTime(1) - bars.GetTime(0) : TimeSpan.FromMinutes(1));

			int lastCompleteIndex = lastIndex == bars.Count - 1 && lastIndex > firstIndex ? lastIndex - 1 : lastIndex;
			to = bars.GetTime(lastCompleteIndex);
		}

		/// <summary>
		/// Makes sure 1-tick data for the user's current range is loaded or loading. Returns a short
		/// status message to show on the chart, or null once the tick data is ready.
		/// </summary>
		private string EnsureTickData(ChartControl chartControl, Bars bars, DateTime from, DateTime to, string anchorKey)
		{
			if ((to - from).TotalDays > MaxTickDataDays)
				return $"range over {MaxTickDataDays} days, using bar approximation";

			lock (tickDataLock)
			{
				if (tickAnchorKey == anchorKey && tickFrom == from)
					return tickVolumes == null ? "tick data unavailable, using bar approximation" : null;

				// one request at a time; once it finishes, the next render asks for the current range
				if (tickRequestPending)
					return "loading tick data...";

				tickRequestPending = true;
			}

			StartTickRequest(chartControl, bars, from, to, anchorKey);
			return "loading tick data...";
		}

		private void StartTickRequest(ChartControl chartControl, Bars bars, DateTime from, DateTime to, string anchorKey)
		{
			double		tickSize	= bars.Instrument.MasterInstrument.TickSize;
			bool		isCrypto	= bars.Instrument.MasterInstrument.InstrumentType == InstrumentType.CryptoCurrency;
			BarsRequest	request		= null;

			try
			{
				request = new BarsRequest(bars.Instrument, from, to)
				{
					BarsPeriod		= new BarsPeriod { BarsPeriodType = BarsPeriodType.Tick, Value = 1 },
					TradingHours	= bars.TradingHours
				};

				lock (tickDataLock)
					tickRequest = request;

				request.Request((completed, errorCode, errorMessage) =>
					OnTickDataLoaded(chartControl, completed, errorCode, from, to, anchorKey, tickSize, isCrypto));
			}
			catch
			{
				CompleteTickRequest(null, from, to, anchorKey, request);
				try { request?.Dispose(); } catch { }
			}
		}

		/// <summary>
		/// Buckets the loaded ticks by price and classifies each one as buying or selling: a trade at or
		/// above the ask was an aggressive buyer, at or below the bid an aggressive seller. When the
		/// quote isn't usable (not recorded, or the trade printed between bid and ask) the tick rule is
		/// used instead: an uptick is a buy, a downtick a sell, and an unchanged price keeps the
		/// previous trade's side.
		/// </summary>
		private void OnTickDataLoaded(ChartControl chartControl, BarsRequest completed, ErrorCode errorCode,
			DateTime from, DateTime to, string anchorKey, double tickSize, bool isCrypto)
		{
			Dictionary<long, LevelVolume> volumes = null;
			try
			{
				Bars ticks = completed?.Bars;
				if (!isTerminated && errorCode == ErrorCode.NoError && ticks != null)
				{
					volumes = new Dictionary<long, LevelVolume>();
					double	previousPrice	= 0;
					int		previousSide	= 0;

					// probe once whether this data carries bid/ask at all, so a provider without quotes
					// just falls back to the tick rule instead of failing the whole load
					bool hasQuotes;
					try
					{
						hasQuotes = ticks.Count > 0 && !double.IsNaN(ticks.GetAsk(0)) && !double.IsNaN(ticks.GetBid(0));
					}
					catch
					{
						hasQuotes = false;
					}

					for (int i = 0; i < ticks.Count; i++)
					{
						double	price	= ticks.GetClose(i);
						double	ask		= hasQuotes ? ticks.GetAsk(i) : 0;
						double	bid		= hasQuotes ? ticks.GetBid(i) : 0;

						// a crossed/equal or missing quote can't tell buyers from sellers
						int side;
						if (ask > bid && bid > 0 && price >= ask)
							side = 1;
						else if (ask > bid && bid > 0 && price <= bid)
							side = -1;
						else if (previousPrice > 0 && price > previousPrice)
							side = 1;
						else if (previousPrice > 0 && price < previousPrice)
							side = -1;
						else
							side = previousSide;

						previousPrice = price;
						if (side != 0)
							previousSide = side;

						DateTime time = ticks.GetTime(i);
						if (time <= from || time > to)
							continue;

						double volume = ToVolume(ticks.GetVolume(i), isCrypto);
						long priceInTicks = (long)Math.Round(price / tickSize);
						if (side > 0)
							AddVolume(volumes, priceInTicks, volume, 0);
						else if (side < 0)
							AddVolume(volumes, priceInTicks, 0, volume);
						else
							AddVolume(volumes, priceInTicks, volume / 2, volume / 2);
					}

					if (volumes.Count == 0)
						volumes = null;
				}
			}
			catch
			{
				volumes = null;
			}

			CompleteTickRequest(volumes, from, to, anchorKey, completed);

			// don't dispose the request from inside its own callback - hop to the UI thread first
			try
			{
				chartControl.Dispatcher.BeginInvoke(new Action(() =>
				{
					try { completed?.Dispose(); } catch { }
					if (!isTerminated)
						RequestRepaint(chartControl);
				}));
			}
			catch { }
		}

		private void CompleteTickRequest(Dictionary<long, LevelVolume> volumes, DateTime from, DateTime to, string anchorKey, BarsRequest request)
		{
			lock (tickDataLock)
			{
				tickVolumes			= volumes;
				tickAnchorKey		= anchorKey;
				tickFrom			= from;
				tickTo				= to;
				tickDataVersion++;
				tickRequestPending	= false;
				if (ReferenceEquals(tickRequest, request))
					tickRequest = null;
			}
		}

		/// <summary>
		/// Picks the volume source - tick data loaded for exactly this range (plus the bar
		/// approximation for any bars that formed after it loaded), or the bar approximation alone -
		/// and rebuilds the rows, POC, Value Area and delta only if that data or a setting changed.
		/// </summary>
		private void RebuildProfile(Bars bars, int firstIndex, int lastIndex, DateTime tickWindowFrom, string anchorKey, bool preferTickData)
		{
			double							tickSize		= bars.Instrument.MasterInstrument.TickSize;
			Dictionary<long, LevelVolume>	tickSource		= null;
			DateTime						tickCoveredTo	= DateTime.MinValue;
			int								version			= 0;

			if (preferTickData)
				lock (tickDataLock)
					if (tickVolumes != null && tickAnchorKey == anchorKey && tickFrom == tickWindowFrom)
					{
						tickSource		= tickVolumes;
						tickCoveredTo	= tickTo;
						version			= tickDataVersion;
					}

			Dictionary<long, LevelVolume>	approximated	= null;
			string							sourceKey;

			if (tickSource != null)
			{
				int tailFirstIndex = FirstIndexAfter(bars, tickCoveredTo);
				if (tailFirstIndex <= lastIndex)
				{
					approximated	= GetApproximateVolumes(bars, tailFirstIndex, lastIndex, tickSize);
					sourceKey		= "T" + version + "+A" + approxCacheKey;
				}
				else
					sourceKey = "T" + version;
			}
			else
			{
				approximated	= GetApproximateVolumes(bars, firstIndex, lastIndex, tickSize);
				sourceKey		= "A" + approxCacheKey;
			}

			string key = sourceKey + "|" + TicksPerRow + "|" + MaxRows + "|" + ValueAreaPercent.ToString("R");
			if (key == profileCacheKey)
				return;

			Dictionary<long, LevelVolume> source;
			if (tickSource != null && approximated != null)
			{
				source = new Dictionary<long, LevelVolume>(tickSource);
				foreach (KeyValuePair<long, LevelVolume> level in approximated)
					AddVolume(source, level.Key, level.Value.Buy, level.Value.Sell);
			}
			else
				source = tickSource ?? approximated;

			profileCacheKey	= key;
			usingTickData	= tickSource != null;
			BuildRows(source, tickSize);
		}

		/// <summary>
		/// Approximates the volume at each price by spreading every bar's volume evenly across the
		/// ticks between its low and high, split into buying/selling by where the bar closed within
		/// its range (a close at the high counts as all buying, at the low as all selling). Cached
		/// until those bars change, so a still-forming last bar keeps the profile updating live.
		/// </summary>
		private Dictionary<long, LevelVolume> GetApproximateVolumes(Bars bars, int firstIndex, int lastIndex, double tickSize)
		{
			string key = string.Join("|", bars.GetTime(firstIndex).Ticks, firstIndex, lastIndex, bars.Count,
				bars.GetVolume(lastIndex), bars.GetHigh(lastIndex), bars.GetLow(lastIndex), bars.GetClose(lastIndex), tickSize);
			if (key == approxCacheKey && approxVolumes != null)
				return approxVolumes;

			bool							isCrypto	= bars.Instrument.MasterInstrument.InstrumentType == InstrumentType.CryptoCurrency;
			Dictionary<long, LevelVolume>	volumes		= new();

			for (int i = firstIndex; i <= lastIndex; i++)
			{
				double volume = ToVolume(bars.GetVolume(i), isCrypto);
				if (volume <= 0)
					continue;

				double	barHigh		= bars.GetHigh(i);
				double	barLow		= bars.GetLow(i);
				double	barRange	= barHigh - barLow;
				double	buyShare	= barRange > 0 ? Math.Max(0, Math.Min(1, (bars.GetClose(i) - barLow) / barRange)) : 0.5;

				long low	= (long)Math.Round(barLow / tickSize);
				long high	= (long)Math.Round(barHigh / tickSize);
				if (high < low)
					(low, high) = (high, low);

				double perTick		= volume / (high - low + 1);
				double buyPerTick	= perTick * buyShare;
				double sellPerTick	= perTick - buyPerTick;
				for (long priceInTicks = low; priceInTicks <= high; priceInTicks++)
					AddVolume(volumes, priceInTicks, buyPerTick, sellPerTick);
			}

			approxVolumes	= volumes;
			approxCacheKey	= key;
			return volumes;
		}

		private void BuildRows(Dictionary<long, LevelVolume> volumes, double tickSize)
		{
			ClearProfile();
			profileTickSize = tickSize;

			if (volumes == null || volumes.Count == 0)
				return;

			long	minTick		= volumes.Keys.Min();
			long	maxTick		= volumes.Keys.Max();
			long	spanTicks	= maxTick - minTick + 1;

			effectiveTicksPerRow	= (int)Math.Min(int.MaxValue, Math.Max(TicksPerRow, Math.Ceiling(spanTicks / (double)MaxRows)));
			firstRow				= FloorDiv(minTick, effectiveTicksPerRow);

			long		rowCount	= FloorDiv(maxTick, effectiveTicksPerRow) - firstRow + 1;
			double[]	rows		= new double[rowCount];
			double[]	buys		= new double[rowCount];
			double[]	sells		= new double[rowCount];

			foreach (KeyValuePair<long, LevelVolume> level in volumes)
			{
				long index = FloorDiv(level.Key, effectiveTicksPerRow) - firstRow;
				buys[index]		+= level.Value.Buy;
				sells[index]	+= level.Value.Sell;
			}

			double	total		= 0;
			double	buyTotal	= 0;
			double	sellTotal	= 0;
			double	maxDelta	= 0;
			int		poc			= 0;
			for (int i = 0; i < rows.Length; i++)
			{
				rows[i]		= buys[i] + sells[i];
				total		+= rows[i];
				buyTotal	+= buys[i];
				sellTotal	+= sells[i];
				maxDelta	= Math.Max(maxDelta, Math.Abs(buys[i] - sells[i]));
				if (rows[i] > rows[poc])
					poc = i;
			}

			if (total <= 0)
				return;

			// Value Area: starting at the POC, keep adding whichever neighbouring row (above or below)
			// has more volume until the configured share of the total volume is covered
			double	target	= total * ValueAreaPercent / 100.0;
			double	covered	= rows[poc];
			int		low		= poc;
			int		high	= poc;
			while (covered < target && (low > 0 || high < rows.Length - 1))
			{
				double below = low > 0 ? rows[low - 1] : -1;
				double above = high < rows.Length - 1 ? rows[high + 1] : -1;
				if (above >= below)
					covered += rows[++high];
				else
					covered += rows[--low];
			}

			rowVolumes			= rows;
			rowBuy				= buys;
			rowSell				= sells;
			totalVolume			= total;
			totalBuy			= buyTotal;
			totalSell			= sellTotal;
			maxRowVolume		= rows[poc];
			maxAbsRowDelta		= maxDelta;
			pocRowIndex			= poc;
			valueAreaLowIndex	= low;
			valueAreaHighIndex	= high;
		}

		private void ClearProfile()
		{
			rowVolumes			= null;
			rowBuy				= null;
			rowSell				= null;
			pocRowIndex			= -1;
			valueAreaLowIndex	= -1;
			valueAreaHighIndex	= -1;
			totalVolume			= 0;
			totalBuy			= 0;
			totalSell			= 0;
			maxRowVolume		= 0;
			maxAbsRowDelta		= 0;
		}

		private static void AddVolume(Dictionary<long, LevelVolume> volumes, long priceInTicks, double buy, double sell)
		{
			volumes.TryGetValue(priceInTicks, out LevelVolume level);
			level.Buy	+= buy;
			level.Sell	+= sell;
			volumes[priceInTicks] = level;
		}

		// A row covers the ticks [row * n, row * n + n - 1]; each tick level spans half a tick either
		// side of its price, so the row's drawn edges sit half a tick outside its first/last price.
		private long	RowStartTick(int index)			=> (firstRow + index) * effectiveTicksPerRow;
		private double	RowBottomEdge(int index)		=> (RowStartTick(index) - 0.5) * profileTickSize;
		private double	RowTopEdge(int index)			=> (RowStartTick(index) + effectiveTicksPerRow - 0.5) * profileTickSize;
		private double	RowBottomTickPrice(int index)	=> RowStartTick(index) * profileTickSize;
		private double	RowTopTickPrice(int index)		=> (RowStartTick(index) + effectiveTicksPerRow - 1) * profileTickSize;
		private double	RowCenterPrice(int index)		=> Math.Round(RowStartTick(index) + (effectiveTicksPerRow - 1) / 2.0) * profileTickSize;

		private static long FloorDiv(long value, long divisor) => value >= 0 ? value / divisor : -((-value + divisor - 1) / divisor);

		private static double ToVolume(long rawVolume, bool isCrypto) => isCrypto ? Core.Globals.ToCryptocurrencyVolume(rawVolume) : rawVolume;

		/// <summary>Index of the first bar stamped at or after <paramref name="time"/> (Count if none).</summary>
		private static int FirstIndexAtOrAfter(Bars bars, DateTime time)
		{
			int low = 0, high = bars.Count;
			while (low < high)
			{
				int mid = (low + high) / 2;
				if (bars.GetTime(mid) < time)
					low = mid + 1;
				else
					high = mid;
			}
			return low;
		}

		/// <summary>Index of the first bar stamped strictly after <paramref name="time"/> (Count if none).</summary>
		private static int FirstIndexAfter(Bars bars, DateTime time)
		{
			int index = FirstIndexAtOrAfter(bars, time);
			while (index < bars.Count && bars.GetTime(index) <= time)
				index++;
			return index;
		}

		/// <summary>Index of the last bar stamped at or before <paramref name="time"/> (-1 if none).</summary>
		private static int LastIndexAtOrBefore(Bars bars, DateTime time)
		{
			int low = -1, high = bars.Count - 1;
			while (low < high)
			{
				int mid = (low + high + 1) / 2;
				if (bars.GetTime(mid) <= time)
					low = mid;
				else
					high = mid - 1;
			}
			return low;
		}

		/// <summary>ChartControl.InvalidateVisual() alone doesn't reliably repaint the Direct2D surface drawing tools render into.</summary>
		private static void RequestRepaint(ChartControl chartControl)
		{
			try
			{
				foreach (ChartPanel panel in chartControl.ChartPanels)
					panel.InvalidateVisual();
				chartControl.InvalidateVisual();
			}
			catch { }
		}

		#endregion

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name			= "Manual Volume Profile";
				Description		= "Hand-drawn (fixed range) volume profile: click a start and an end point to see the volume traded at each price in that range, with the Point of Control, Value Area and buy/sell delta.";
				DrawingState	= DrawingState.Building;

				StartAnchor				= new ChartAnchor { IsEditing = true, DrawingTool = this };
				EndAnchor				= new ChartAnchor { IsEditing = true, DrawingTool = this };
				StartAnchor.DisplayName	= "Start";
				EndAnchor.DisplayName	= "End";

				UseTickData			= true;
				MaxTickDataDays		= 5;
				TicksPerRow			= 1;
				MaxRows				= 150;
				ValueAreaPercent	= 70;
				WidthPercent		= 60;
				DeltaDisplay		= ManualProfileDeltaMode.SplitBars;

				ShowValueAreaLines	= true;
				ExtendPocRight		= false;
				ExtendValueAreaRight	= false;
				ShowLabels			= true;
				ShowRangeBox		= true;
				ShowPlaceholder		= true;

				// bake the transparency into the color's own alpha channel rather than relying on
				// Brush.Opacity, so it survives the WPF-to-Direct2D brush conversion unchanged
				ProfileBrush	= new SolidColorBrush(Color.FromArgb(90,  128, 128, 128));
				ValueAreaBrush	= new SolidColorBrush(Color.FromArgb(120, Colors.SteelBlue.R, Colors.SteelBlue.G, Colors.SteelBlue.B));
				BuyBrush		= new SolidColorBrush(Color.FromArgb(150, 38, 166, 91));
				SellBrush		= new SolidColorBrush(Color.FromArgb(150, 220, 53, 69));
				DeltaColumnBuyBrush		= new SolidColorBrush(Color.FromArgb(150, 38, 166, 91));
				DeltaColumnSellBrush	= new SolidColorBrush(Color.FromArgb(150, 220, 53, 69));
				DeltaTextBuyBrush		= new SolidColorBrush(Color.FromRgb(38, 166, 91));
				DeltaTextSellBrush		= new SolidColorBrush(Color.FromRgb(220, 53, 69));
				PocStroke	= new Stroke(Brushes.Gold,      DashStyleHelper.Solid, 2f);
				ValueAreaStroke	= new Stroke(Brushes.SteelBlue, DashStyleHelper.Dash,  1f);
				RangeBoxStroke	= new Stroke(Brushes.DarkGray,  DashStyleHelper.Dot,   1f, 60);
			}
			else if (State == State.Terminated)
				Dispose();
		}
	}

	public static partial class Draw
	{
		private static ManualVolumeProfile ManualVolumeProfileCore(NinjaScriptBase owner, string tag,
			int startBarsAgo, DateTime startTime, int endBarsAgo, DateTime endTime, double y)
		{
			if (owner == null)
				throw new ArgumentException("owner");

			if (string.IsNullOrWhiteSpace(tag))
				throw new ArgumentException(@"tag cant be null or empty", nameof(tag));

			if (startBarsAgo == int.MinValue && startTime == Core.Globals.MinDate)
				throw new ArgumentException("start value required");

			if (endBarsAgo == int.MinValue && endTime == Core.Globals.MinDate)
				throw new ArgumentException("end value required");

			if (DrawingTool.GetByTagOrNew(owner, typeof(ManualVolumeProfile), tag, null) is not ManualVolumeProfile profile)
				return null;

			DrawingTool.SetDrawingToolCommonValues(profile, tag, false, owner, false);

			ChartAnchor startAnchor	= DrawingTool.CreateChartAnchor(owner, startBarsAgo, startTime, y);
			ChartAnchor endAnchor	= DrawingTool.CreateChartAnchor(owner, endBarsAgo, endTime, y);

			startAnchor.CopyDataValues(profile.StartAnchor);
			endAnchor.CopyDataValues(profile.EndAnchor);

			profile.SetState(State.Active);
			return profile;
		}

		/// <summary>Draws a manual (fixed range) volume profile between two bars.</summary>
		/// <param name="owner">The hosting NinjaScript object which is calling the draw method</param>
		/// <param name="tag">A user defined unique id used to reference the draw object</param>
		/// <param name="startBarsAgo">The bar where the range starts. For example, a value of 10 starts the range 10 bars back.</param>
		/// <param name="endBarsAgo">The bar where the range ends</param>
		/// <param name="y">The price the anchors are placed at (only affects where the selection handles sit)</param>
		/// <returns></returns>
		public static ManualVolumeProfile ManualVolumeProfile(NinjaScriptBase owner, string tag, int startBarsAgo, int endBarsAgo, double y) =>
			ManualVolumeProfileCore(owner, tag, startBarsAgo, Core.Globals.MinDate, endBarsAgo, Core.Globals.MinDate, y);

		/// <summary>Draws a manual (fixed range) volume profile between two times.</summary>
		/// <param name="owner">The hosting NinjaScript object which is calling the draw method</param>
		/// <param name="tag">A user defined unique id used to reference the draw object</param>
		/// <param name="startTime">The time where the range starts</param>
		/// <param name="endTime">The time where the range ends</param>
		/// <param name="y">The price the anchors are placed at (only affects where the selection handles sit)</param>
		/// <returns></returns>
		public static ManualVolumeProfile ManualVolumeProfile(NinjaScriptBase owner, string tag, DateTime startTime, DateTime endTime, double y) =>
			ManualVolumeProfileCore(owner, tag, int.MinValue, startTime, int.MinValue, endTime, y);
	}
}
