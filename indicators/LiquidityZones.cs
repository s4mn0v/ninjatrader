#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

//This namespace holds Indicators in this folder and is required. Do not change it.
namespace NinjaTrader.NinjaScript.Indicators
{
	public enum LiquidityZoneStrengthSource
	{
		Volatility,
		Volume,
		VolatilityTimesVolume
	}

	public enum LiquidityZoneSweepAction
	{
		Remove,
		Fade,
		Keep
	}

	/// <summary>
	/// Liquidity zones: stop orders pile up just beyond swing highs (buy stops of the shorts) and
	/// swing lows (sell stops of the longs). Each confirmed swing leaves a zone at its price, colored
	/// by how strong the volatility of the swing candle was compared with the recent bars, from weak
	/// to strong. A swing is only confirmed once the bars to its right have closed, so nothing is drawn
	/// or changed while a bar is still forming. The indicator only works on closed bars and draws
	/// everything itself in OnRender: no tick data, no Tick Replay and no drawing objects.
	/// </summary>
	public class LiquidityZones : Indicator
	{
		private class Zone
		{
			public int		StartBar;
			public int		EndBar = -1;	// bar where price swept the zone; -1 while it is untouched
			public double	Level;			// the swing high or low
			public double	FarEdge;		// the edge beyond the swing where the resting stops end
			public bool		IsHigh;
			public double	Strength;		// 0 = weakest, 1 = strongest of the recent bars
		}

		private readonly List<Zone>	zones		= new List<Zone>();
		private readonly object		zoneLock	= new object();

		// the strength metric of the last StrengthLookback bars, as a ring buffer
		private double[]	metricHistory;
		private int			metricCount;
		private ATR			atr;

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name						= "Liquidity Zones";
				Description					= "Liquidity zones beyond swing highs and lows, colored by the strength of the swing's volatility. Confirmed on bar close.";
				Calculate					= Calculate.OnBarClose;
				IsOverlay					= true;
				DisplayInDataBox			= false;
				DrawOnPricePanel			= true;
				PaintPriceMarkers			= false;
				IsSuspendedWhileInactive	= true;

				SwingStrength		= 1;

				StrengthSource		= LiquidityZoneStrengthSource.Volatility;
				StrengthLookback	= 400;
				MinStrengthPercent	= 0;

				AtrPeriod			= 100;
				ZoneHeightAtr		= 0.1;
				SweepAction			= LiquidityZoneSweepAction.Remove;
				ExtendBars			= 10;
				MaxZoneAgeBars		= 500;
				MaxZones			= 300;

				WeakBrush			= new SolidColorBrush(Color.FromRgb(66, 135, 245));
				MediumBrush			= new SolidColorBrush(Color.FromRgb(245, 197, 66));
				StrongBrush			= new SolidColorBrush(Color.FromRgb(255, 59, 48));
				WeakBrush.Freeze();
				MediumBrush.Freeze();
				StrongBrush.Freeze();
				MaxLineWidth		= 3;
				BandOpacity			= 25;
				FadedOpacity		= 30;
				ShowPriceLabels		= false;
				ShowLegend			= true;
			}
			else if (State == State.Configure)
			{
				// zones are only ever confirmed by closed bars
				Calculate = Calculate.OnBarClose;
			}
			else if (State == State.DataLoaded)
			{
				atr				= ATR(AtrPeriod);
				metricHistory	= new double[StrengthLookback];
				metricCount		= 0;

				lock (zoneLock)
					zones.Clear();
			}
		}

		protected override void OnBarUpdate()
		{
			metricHistory[CurrentBar % metricHistory.Length] = MetricAt(0);
			metricCount = Math.Min(metricCount + 1, metricHistory.Length);

			lock (zoneLock)
			{
				// the bar that just closed may have swept older zones; new zones can't be swept by it,
				// because the bars to the right of a swing never trade beyond it
				UpdateZones();

				int s = SwingStrength;
				if (CurrentBar < 2 * s)
					return;

				if (IsSwingHigh(s))
					AddZone(true, s);
				if (IsSwingLow(s))
					AddZone(false, s);
			}
		}

		#region Zone logic

		/// <summary>A swing high is higher than the bars on its left and not exceeded by the bars on its right.</summary>
		private bool IsSwingHigh(int s)
		{
			double pivot = High[s];
			for (int i = 1; i <= s; i++)
				if (High[s + i] >= pivot || High[s - i] > pivot)
					return false;
			return true;
		}

		private bool IsSwingLow(int s)
		{
			double pivot = Low[s];
			for (int i = 1; i <= s; i++)
				if (Low[s + i] <= pivot || Low[s - i] < pivot)
					return false;
			return true;
		}

		private void AddZone(bool isHigh, int barsAgo)
		{
			double strength = PercentileOf(MetricAt(barsAgo));
			if (strength * 100 < MinStrengthPercent)
				return;

			// with no band the zone still ends one tick beyond the swing, where the stops get hit
			double level	= isHigh ? High[barsAgo] : Low[barsAgo];
			double band		= ZoneHeightAtr > 0 ? Math.Max(TickSize, atr[barsAgo] * ZoneHeightAtr) : TickSize;
			double farEdge	= Instrument.MasterInstrument.RoundToTickSize(isHigh ? level + band : level - band);

			zones.Add(new Zone
			{
				StartBar	= CurrentBar - barsAgo,
				Level		= level,
				FarEdge		= farEdge,
				IsHigh		= isHigh,
				Strength	= strength
			});

			if (zones.Count > MaxZones)
				zones.RemoveRange(0, zones.Count - MaxZones);
		}

		/// <summary>Ages out old zones and applies the sweep action to zones the last bar traded through.</summary>
		private void UpdateZones()
		{
			for (int i = zones.Count - 1; i >= 0; i--)
			{
				Zone zone = zones[i];
				if (MaxZoneAgeBars > 0 && CurrentBar - zone.StartBar > MaxZoneAgeBars)
				{
					zones.RemoveAt(i);
					continue;
				}

				if (zone.EndBar >= 0 || SweepAction == LiquidityZoneSweepAction.Keep)
					continue;

				bool swept = zone.IsHigh ? High[0] >= zone.FarEdge : Low[0] <= zone.FarEdge;
				if (!swept)
					continue;

				if (SweepAction == LiquidityZoneSweepAction.Remove)
					zones.RemoveAt(i);
				else
					zone.EndBar = CurrentBar;
			}
		}

		private double MetricAt(int barsAgo)
		{
			double range = High[barsAgo] - Low[barsAgo];
			switch (StrengthSource)
			{
				case LiquidityZoneStrengthSource.Volume:				return Volume[barsAgo];
				case LiquidityZoneStrengthSource.VolatilityTimesVolume:	return range * Volume[barsAgo];
				default:												return range;
			}
		}

		/// <summary>
		/// Share of the recent bars whose metric is below the value, from 0 to 1. A rank rather than
		/// min-max scaling, so one freak candle doesn't wash out the colors of every other zone.
		/// </summary>
		private double PercentileOf(double value)
		{
			if (metricCount == 0)
				return 0.5;

			int below = 0, equal = 0;
			for (int i = 0; i < metricCount; i++)
			{
				if (metricHistory[i] < value)
					below++;
				else if (metricHistory[i] == value)
					equal++;
			}
			return (below + 0.5 * equal) / metricCount;
		}

		#endregion

		#region Rendering

		protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			base.OnRender(chartControl, chartScale);

			if (IsInHitTest || ChartBars == null || ChartBars.Count == 0)
				return;

			int		fromIndex	= ChartBars.FromIndex;
			int		toIndex		= ChartBars.ToIndex;
			float	panelRight	= ChartPanel.X + ChartPanel.W;
			float	activeRight	= Math.Min(panelRight, chartControl.GetXByBarIndex(ChartBars, ChartBars.Count - 1) + ExtendBars * chartControl.Properties.BarDistance);

			List<Zone> visible = new List<Zone>();
			lock (zoneLock)
			{
				foreach (Zone zone in zones)
				{
					double top		= Math.Max(zone.Level, zone.FarEdge);
					double bottom	= Math.Min(zone.Level, zone.FarEdge);
					if (zone.StartBar <= toIndex && (zone.EndBar < 0 || zone.EndBar >= fromIndex)
						&& top >= chartScale.MinValue && bottom <= chartScale.MaxValue)
						visible.Add(zone);
				}
			}

			if (visible.Count > 0)
				DrawZones(chartControl, chartScale, visible, activeRight);

			if (ShowLegend)
				DrawLegend(chartControl, panelRight);
		}

		private void DrawZones(ChartControl chartControl, ChartScale chartScale, List<Zone> visible, float activeRight)
		{
			// weakest first, so the strong zones end up on top
			visible.Sort((a, b) => a.Strength.CompareTo(b.Strength));

			using (SharpDX.Direct2D1.SolidColorBrush lineBrush	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0f, 0f, 0f, 0f)))
			using (SharpDX.Direct2D1.SolidColorBrush bandBrush	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0f, 0f, 0f, 0f)))
			using (SharpDX.DirectWrite.TextFormat labelFormat	= new SimpleFont("Arial", 10).ToDirectWriteTextFormat())
			{
				labelFormat.TextAlignment	= SharpDX.DirectWrite.TextAlignment.Trailing;
				labelFormat.WordWrapping	= SharpDX.DirectWrite.WordWrapping.NoWrap;

				foreach (Zone zone in visible)
				{
					bool	faded	= zone.EndBar >= 0;
					float	x1		= chartControl.GetXByBarIndex(ChartBars, zone.StartBar);
					float	x2		= faded ? chartControl.GetXByBarIndex(ChartBars, zone.EndBar) : activeRight;
					if (x2 <= x1)
						x2 = x1 + 1;

					float	yLevel	= chartScale.GetYByValue(zone.Level);
					float	yEdge	= chartScale.GetYByValue(zone.FarEdge);
					Color	color	= StrengthColor(zone.Strength);
					float	alpha	= faded ? FadedOpacity / 100f : 1f;

					if (ZoneHeightAtr > 0)
					{
						bandBrush.Color = ToColor4(color, BandOpacity / 100f * alpha);
						RenderTarget.FillRectangle(new SharpDX.RectangleF(x1, Math.Min(yLevel, yEdge), x2 - x1, Math.Max(1f, Math.Abs(yEdge - yLevel))), bandBrush);
					}

					lineBrush.Color = ToColor4(color, alpha);
					float width = 1f + (float)zone.Strength * Math.Max(0, MaxLineWidth - 1);
					RenderTarget.DrawLine(new SharpDX.Vector2(x1, yLevel), new SharpDX.Vector2(x2, yLevel), lineBrush, width);

					if (ShowPriceLabels && !faded)
					{
						// above a high zone's line, below a low zone's line, so it sits inside the band
						float labelY = zone.IsHigh ? yLevel - 15f : yLevel + 2f;
						using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, Instrument.MasterInstrument.FormatPrice(zone.Level), labelFormat, 100f, 14f))
							RenderTarget.DrawTextLayout(new SharpDX.Vector2(x2 - 104f, labelY), layout, lineBrush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
					}
				}
			}
		}

		/// <summary>A small color scale on the right edge of the chart: strong at the top, weak at the bottom.</summary>
		private void DrawLegend(ChartControl chartControl, float panelRight)
		{
			const int	steps		= 24;
			const float	barWidth	= 10f;
			const float	barHeight	= 120f;

			float x = panelRight - barWidth - 8f;
			float y = ChartPanel.Y + (ChartPanel.H - barHeight) / 2f;
			float stepHeight = barHeight / steps;

			using (SharpDX.Direct2D1.SolidColorBrush stepBrush	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0f, 0f, 0f, 0f)))
			using (SharpDX.Direct2D1.Brush textBrush			= chartControl.Properties.ChartText.ToDxBrush(RenderTarget))
			using (SharpDX.DirectWrite.TextFormat textFormat	= new SimpleFont("Arial", 10).ToDirectWriteTextFormat())
			{
				for (int i = 0; i < steps; i++)
				{
					stepBrush.Color = ToColor4(StrengthColor(1.0 - (i + 0.5) / steps), 1f);
					RenderTarget.FillRectangle(new SharpDX.RectangleF(x, y + i * stepHeight, barWidth, stepHeight + 0.5f), stepBrush);
				}

				textFormat.TextAlignment	= SharpDX.DirectWrite.TextAlignment.Trailing;
				textFormat.WordWrapping		= SharpDX.DirectWrite.WordWrapping.NoWrap;
				using (SharpDX.DirectWrite.TextLayout strong = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, "Strong", textFormat, 60f, 14f))
					RenderTarget.DrawTextLayout(new SharpDX.Vector2(x - 64f, y - 2f), strong, textBrush);
				using (SharpDX.DirectWrite.TextLayout weak = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, "Weak", textFormat, 60f, 14f))
					RenderTarget.DrawTextLayout(new SharpDX.Vector2(x - 64f, y + barHeight - 12f), weak, textBrush);
			}
		}

		/// <summary>Three-stop scale: weak color at 0, medium at 0.5, strong at 1.</summary>
		private Color StrengthColor(double strength)
		{
			strength = Math.Max(0, Math.Min(1, strength));
			return strength < 0.5
				? Blend(SolidColorOf(WeakBrush), SolidColorOf(MediumBrush), strength * 2)
				: Blend(SolidColorOf(MediumBrush), SolidColorOf(StrongBrush), (strength - 0.5) * 2);
		}

		private static Color Blend(Color from, Color to, double t)
		{
			return Color.FromRgb(
				(byte)(from.R + (to.R - from.R) * t),
				(byte)(from.G + (to.G - from.G) * t),
				(byte)(from.B + (to.B - from.B) * t));
		}

		private static Color SolidColorOf(Brush brush)
		{
			SolidColorBrush solid = brush as SolidColorBrush;
			return solid != null ? solid.Color : Colors.Gray;
		}

		private static SharpDX.Color4 ToColor4(Color color, float alpha)
		{
			return new SharpDX.Color4(color.R / 255f, color.G / 255f, color.B / 255f, alpha);
		}

		#endregion

		#region Properties

		[Range(1, 20)]
		[Display(Name = "Swing Strength (bars)", GroupName = "1. Swings", Order = 1, Description = "Bars on each side that confirm a swing high or low. The zone is drawn when the last of those bars closes: with 1, right after the next candle closes.")]
		public int SwingStrength { get; set; }

		[Display(Name = "Strength Source", GroupName = "2. Strength", Order = 1, Description = "What makes a zone strong: the volatility (range) of the swing candle, its volume, or both multiplied.")]
		public LiquidityZoneStrengthSource StrengthSource { get; set; }

		[Range(20, 5000)]
		[Display(Name = "Strength Lookback (bars)", GroupName = "2. Strength", Order = 2, Description = "The swing candle is ranked against this many recent bars to decide how weak or strong it is.")]
		public int StrengthLookback { get; set; }

		[Range(0, 100)]
		[Display(Name = "Min Strength (%)", GroupName = "2. Strength", Order = 3, Description = "Zones weaker than this rank are not drawn. 0 = draw all.")]
		public int MinStrengthPercent { get; set; }

		[Range(1, 1000)]
		[Display(Name = "ATR Period", GroupName = "3. Zones", Order = 1)]
		public int AtrPeriod { get; set; }

		[Range(0, 5)]
		[Display(Name = "Zone Height (x ATR)", GroupName = "3. Zones", Order = 2, Description = "Height of the band beyond the swing where the stops rest, as a fraction of the ATR. 0 = line only.")]
		public double ZoneHeightAtr { get; set; }

		[Display(Name = "When Swept", GroupName = "3. Zones", Order = 3, Description = "What happens when price trades through a zone and takes its liquidity: remove it, fade it and stop it at that bar, or keep it as is.")]
		public LiquidityZoneSweepAction SweepAction { get; set; }

		[Range(0, 500)]
		[Display(Name = "Extend Right (bars)", GroupName = "3. Zones", Order = 4, Description = "How far untouched zones reach past the last bar.")]
		public int ExtendBars { get; set; }

		[Range(0, 100000)]
		[Display(Name = "Max Zone Age (bars)", GroupName = "3. Zones", Order = 5, Description = "Zones older than this are removed. 0 = never.")]
		public int MaxZoneAgeBars { get; set; }

		[Range(10, 5000)]
		[Display(Name = "Max Zones", GroupName = "3. Zones", Order = 6, Description = "Oldest zones are dropped beyond this count.")]
		public int MaxZones { get; set; }

		[XmlIgnore]
		[Display(Name = "Weak Color", GroupName = "4. Display", Order = 1)]
		public Brush WeakBrush { get; set; }

		[Browsable(false)]
		public string WeakBrushSerializable
		{
			get { return Serialize.BrushToString(WeakBrush); }
			set { WeakBrush = Serialize.StringToBrush(value); }
		}

		[XmlIgnore]
		[Display(Name = "Medium Color", GroupName = "4. Display", Order = 2)]
		public Brush MediumBrush { get; set; }

		[Browsable(false)]
		public string MediumBrushSerializable
		{
			get { return Serialize.BrushToString(MediumBrush); }
			set { MediumBrush = Serialize.StringToBrush(value); }
		}

		[XmlIgnore]
		[Display(Name = "Strong Color", GroupName = "4. Display", Order = 3)]
		public Brush StrongBrush { get; set; }

		[Browsable(false)]
		public string StrongBrushSerializable
		{
			get { return Serialize.BrushToString(StrongBrush); }
			set { StrongBrush = Serialize.StringToBrush(value); }
		}

		[Range(1, 8)]
		[Display(Name = "Max Line Width", GroupName = "4. Display", Order = 4, Description = "The strongest zones get this line width; the weakest get 1.")]
		public int MaxLineWidth { get; set; }

		[Range(0, 100)]
		[Display(Name = "Band Opacity (%)", GroupName = "4. Display", Order = 5)]
		public int BandOpacity { get; set; }

		[Range(5, 100)]
		[Display(Name = "Swept Zone Opacity (%)", GroupName = "4. Display", Order = 6, Description = "Opacity of zones that were swept, when When Swept is Fade.")]
		public int FadedOpacity { get; set; }

		[Display(Name = "Show Price Labels", GroupName = "4. Display", Order = 7)]
		public bool ShowPriceLabels { get; set; }

		[Display(Name = "Show Legend", GroupName = "4. Display", Order = 8, Description = "Color scale from weak to strong on the right edge of the chart.")]
		public bool ShowLegend { get; set; }

		#endregion
	}
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private LiquidityZones[] cacheLiquidityZones;
		public LiquidityZones LiquidityZones()
		{
			return LiquidityZones(Input);
		}

		public LiquidityZones LiquidityZones(ISeries<double> input)
		{
			if (cacheLiquidityZones != null)
				for (int idx = 0; idx < cacheLiquidityZones.Length; idx++)
					if (cacheLiquidityZones[idx] != null &&  cacheLiquidityZones[idx].EqualsInput(input))
						return cacheLiquidityZones[idx];
			return CacheIndicator<LiquidityZones>(new LiquidityZones(), input, ref cacheLiquidityZones);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.LiquidityZones LiquidityZones()
		{
			return indicator.LiquidityZones(Input);
		}

		public Indicators.LiquidityZones LiquidityZones(ISeries<double> input )
		{
			return indicator.LiquidityZones(input);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.LiquidityZones LiquidityZones()
		{
			return indicator.LiquidityZones(Input);
		}

		public Indicators.LiquidityZones LiquidityZones(ISeries<double> input )
		{
			return indicator.LiquidityZones(input);
		}
	}
}

#endregion
