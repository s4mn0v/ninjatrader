#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

//This namespace holds Indicators in this folder and is required. Do not change it.
namespace NinjaTrader.NinjaScript.Indicators
{
	/// <summary>
	/// Deep-chart style trade bubbles. Every individual trade is classified as aggressive buying
	/// (it hit the ask) or aggressive selling (it hit the bid); consecutive same-side trades that
	/// arrive within a short window are merged into one "print", so a large order filled in many
	/// small pieces shows up as the large order it really was. Prints above the size filter are
	/// drawn as bubbles at their exact price, with the bubble's area proportional to the volume.
	/// Historical bubbles come from a 1-tick data series (no Tick Replay required); real-time
	/// bubbles come straight from the live trade feed.
	/// </summary>
	public class DeepChartBubbles : Indicator
	{
		// how many recent prints the adaptive filter's average size follows
		private const int averagePrintCount = 500;

		private struct Bubble
		{
			public int		BarIndex;
			public double	Price;
			public double	Volume;
			public bool		IsBuy;
		}

		private readonly List<Bubble>	bubbles		= new List<Bubble>();
		private readonly object			bubbleLock	= new object();

		// the print currently being built from consecutive same-side trades
		private bool		hasPending;
		private bool		pendingIsBuy;
		private double		pendingPrice;
		private double		pendingVolume;
		private double		pendingNotional;
		private DateTime	pendingFirstTime;
		private DateTime	pendingLastTime;

		// tick rule fallback state and the adaptive filter's running average print size
		private double	lastTradePrice;
		private int		lastSide;
		private double	averagePrintSize;
		private bool	hasAverage;
		private bool?	historicalHasQuotes;
		private bool	isCrypto;

		// how the chart's bars are stamped, for placing each trade on the bar it really belongs to
		private bool		isSupportedChart;
		private bool		closeTimeStamps;
		private TimeSpan	primaryBarSpan;

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name						= "Deep Chart Bubbles";
				Description					= "Deep chart style trade bubbles: aggressive buy/sell prints drawn at their exact price, sized by volume.";
				Calculate					= Calculate.OnBarClose;
				IsOverlay					= true;
				DisplayInDataBox			= false;
				DrawOnPricePanel			= true;
				PaintPriceMarkers			= false;
				IsSuspendedWhileInactive	= false;

				MinPrintSize		= 10;
				AdaptiveMultiplier	= 5;
				AggregationMs		= 100;
				MergeAcrossPrices	= false;
				MaxBubblesPerBar	= 3;

				BubbleScale			= 1.5;
				MinRadius			= 4;
				MaxRadius			= 40;
				FitInsideBar		= true;
				FillOpacity			= 45;
				ShowSizeText		= true;
				TextMinRadius		= 9;
				MaxBubbles			= 20000;

				BuyBrush			= new SolidColorBrush(Color.FromRgb(38, 166, 154));
				SellBrush			= new SolidColorBrush(Color.FromRgb(239, 83, 80));
				BuyBrush.Freeze();
				SellBrush.Freeze();
			}
			else if (State == State.Configure)
			{
				// daily and longer bars would need weeks of tick data for bubbles too small to read
				BarsPeriodType periodType = BarsPeriod != null ? BarsPeriod.BarsPeriodType : BarsPeriodType.Minute;
				isSupportedChart = periodType != BarsPeriodType.Day && periodType != BarsPeriodType.Week
					&& periodType != BarsPeriodType.Month && periodType != BarsPeriodType.Year;

				// every individual trade, for building the historical bubbles
				if (isSupportedChart)
					AddDataSeries(BarsPeriodType.Tick, 1);
			}
			else if (State == State.DataLoaded)
			{
				lock (bubbleLock)
				{
					bubbles.Clear();
					hasPending = false;
				}

				lastTradePrice		= 0;
				lastSide			= 0;
				hasAverage			= false;
				historicalHasQuotes	= null;
				isCrypto			= Instrument.MasterInstrument.InstrumentType == InstrumentType.CryptoCurrency;

				// time-based bars are stamped with their close; minute and second bars also have a known
				// length, which tells a trade inside a bar apart from one in a hole in the chart's data
				BarsPeriod primaryPeriod = BarsArray[0].BarsPeriod;
				closeTimeStamps = BarsArray[0].BarsType.IsTimeBased;
				if (primaryPeriod.BarsPeriodType == BarsPeriodType.Minute)
					primaryBarSpan = TimeSpan.FromMinutes(primaryPeriod.Value);
				else if (primaryPeriod.BarsPeriodType == BarsPeriodType.Second)
					primaryBarSpan = TimeSpan.FromSeconds(primaryPeriod.Value);
				else
					primaryBarSpan = TimeSpan.Zero;
			}
		}

		protected override void OnBarUpdate()
		{
			// historical trades come from the 1-tick series; real-time trades come from OnMarketData
			if (BarsInProgress != 1 || State == State.Realtime || CurrentBars[1] < 0)
				return;

			Bars	ticks	= BarsArray[1];
			int		index	= CurrentBars[1];
			double	bid		= 0;
			double	ask		= 0;

			// not every data provider stores the quote with historical ticks; if reading it fails
			// once, stop trying and let the tick rule classify the trades instead
			if (historicalHasQuotes != false)
			{
				try
				{
					ask = ticks.GetAsk(index);
					bid = ticks.GetBid(index);
					historicalHasQuotes = true;
				}
				catch
				{
					historicalHasQuotes = false;
					ask = 0;
					bid = 0;
				}
			}

			ProcessTrade(ticks.GetTime(index), ticks.GetClose(index), ToVolume(ticks.GetVolume(index)), bid, ask);
		}

		protected override void OnMarketData(MarketDataEventArgs e)
		{
			// with the extra 1-tick series on the same instrument this can be raised once per series,
			// so only the primary series' copy is used
			if (!isSupportedChart || State != State.Realtime || BarsInProgress != 0 || e.MarketDataType != MarketDataType.Last)
				return;

			ProcessTrade(e.Time, e.Price, ToVolume(e.Volume), e.Bid, e.Ask);
		}

		#region Trade classification and aggregation

		/// <summary>
		/// Classifies one trade as buying or selling and merges it into the current print. A trade at
		/// or above the ask was an aggressive buyer, at or below the bid an aggressive seller. When the
		/// quote isn't usable (missing, crossed, or the trade printed between bid and ask) the tick
		/// rule decides: an uptick is a buy, a downtick a sell, an unchanged price keeps the last side.
		/// </summary>
		private void ProcessTrade(DateTime time, double price, double volume, double bid, double ask)
		{
			if (volume <= 0 || price <= 0)
				return;

			bool hasQuote = ask > bid && bid > 0;
			int side;
			if (hasQuote && price >= ask)
				side = 1;
			else if (hasQuote && price <= bid)
				side = -1;
			else if (lastTradePrice > 0 && price > lastTradePrice)
				side = 1;
			else if (lastTradePrice > 0 && price < lastTradePrice)
				side = -1;
			else
				side = lastSide;

			lastTradePrice = price;
			if (side == 0)
				return; // the very first trades, before anything can be classified
			lastSide = side;

			bool isBuy = side > 0;

			lock (bubbleLock)
			{
				bool continuesPrint = hasPending
					&& pendingIsBuy == isBuy
					&& (MergeAcrossPrices || pendingPrice.ApproxCompare(price) == 0)
					&& (time - pendingLastTime).TotalMilliseconds <= AggregationMs;

				if (continuesPrint)
				{
					pendingVolume	+= volume;
					pendingNotional	+= price * volume;
					pendingLastTime	= time;
					// a sweep across several prices is placed at its volume-weighted average price
					if (MergeAcrossPrices)
						pendingPrice = Instrument.MasterInstrument.RoundToTickSize(pendingNotional / pendingVolume);
					return;
				}

				FlushPending();

				hasPending			= true;
				pendingIsBuy		= isBuy;
				pendingPrice		= price;
				pendingVolume		= volume;
				pendingNotional		= price * volume;
				pendingFirstTime	= time;
				pendingLastTime		= time;
			}
		}

		/// <summary>Closes the current print: keeps it as a bubble if it passes the filters. Caller holds bubbleLock.</summary>
		private void FlushPending()
		{
			if (!hasPending)
				return;

			hasPending = false;
			double volume = pendingVolume;

			// judge the print against the average of the prints before it, then fold it in
			bool keep = PassesFilter(volume);

			double alpha = 2.0 / (averagePrintCount + 1);
			averagePrintSize = hasAverage ? averagePrintSize + (volume - averagePrintSize) * alpha : volume;
			hasAverage = true;

			int barIndex = PrimaryBarIndexFor(pendingFirstTime);
			if (!keep || barIndex < 0)
				return;

			bubbles.Add(new Bubble
			{
				BarIndex	= barIndex,
				Price		= pendingPrice,
				Volume		= volume,
				IsBuy		= pendingIsBuy
			});

			// trim in chunks rather than one by one, so a long history doesn't shift the list on every print
			if (bubbles.Count > MaxBubbles + Math.Max(100, MaxBubbles / 10))
				bubbles.RemoveRange(0, bubbles.Count - MaxBubbles);
		}

		private bool PassesFilter(double volume)
		{
			if (volume < MinPrintSize)
				return false;
			return AdaptiveMultiplier <= 0 || !hasAverage || volume >= averagePrintSize * AdaptiveMultiplier;
		}

		/// <summary>
		/// Index of the primary bar a trade belongs to. A time-based bar is stamped with its close and
		/// holds the trades before that stamp (a trade exactly at 10:05:00 opens the next 5 minute bar);
		/// a tick-based bar (tick, volume, range...) is stamped with its last trade. Returns -1 for a
		/// trade that falls in a hole in the chart's data, and Count for one whose bar doesn't exist yet.
		/// </summary>
		private int PrimaryBarIndexFor(DateTime time)
		{
			Bars	primary	= BarsArray[0];
			int		low		= 0;
			int		high	= primary.Count;
			while (low < high)
			{
				int			mid		= (low + high) / 2;
				DateTime	barTime	= primary.GetTime(mid);
				if (barTime < time || (closeTimeStamps && barTime == time))
					low = mid + 1;
				else
					high = mid;
			}

			// a live trade newer than a tick-based bar's stamp still belongs to the bar that is forming
			if (low == primary.Count)
				return low > 0 && !closeTimeStamps ? low - 1 : low;

			// the trade happened before this bar opened, while the chart has no bar at all
			if (primaryBarSpan > TimeSpan.Zero && time < primary.GetTime(low) - primaryBarSpan)
				return -1;

			return low;
		}

		private double ToVolume(long rawVolume)
		{
			return isCrypto ? Core.Globals.ToCryptocurrencyVolume(rawVolume) : rawVolume;
		}

		#endregion

		#region Rendering

		protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			base.OnRender(chartControl, chartScale);

			if (IsInHitTest || ChartBars == null || ChartBars.Bars == null)
				return;

			int		fromIndex	= ChartBars.FromIndex;
			int		toIndex		= ChartBars.ToIndex;
			Bars	chartBars	= ChartBars.Bars;

			List<Bubble> visible = new List<Bubble>();
			lock (bubbleLock)
			{
				// bubbles are stored in time order, so binary search the first visible one
				int low = 0, high = bubbles.Count;
				while (low < high)
				{
					int mid = (low + high) / 2;
					if (bubbles[mid].BarIndex < fromIndex)
						low = mid + 1;
					else
						high = mid;
				}

				for (int i = low; i < bubbles.Count && bubbles[i].BarIndex <= toIndex; i++)
					if (FitsBar(bubbles[i], chartBars))
						visible.Add(bubbles[i]);

				// a big print still being aggregated shows up right away instead of on the next trade
				if (hasPending && PassesFilter(pendingVolume))
				{
					Bubble pending = new Bubble { BarIndex = PrimaryBarIndexFor(pendingFirstTime), Price = pendingPrice, Volume = pendingVolume, IsBuy = pendingIsBuy };
					if (pending.BarIndex >= fromIndex && pending.BarIndex <= toIndex && FitsBar(pending, chartBars))
						visible.Add(pending);
				}
			}

			if (MaxBubblesPerBar > 0)
				visible = KeepLargestPerBar(visible, MaxBubblesPerBar);

			if (visible.Count == 0)
				return;

			// half the spacing between bars, so a bubble never spills over the neighboring candles
			float slotRadius = FitInsideBar ? Math.Max(2f, chartControl.Properties.BarDistance * 0.45f) : float.MaxValue;

			// draw the biggest first so smaller bubbles stay visible on top of them
			visible.Sort((a, b) => b.Volume.CompareTo(a.Volume));

			float fillAlpha = FillOpacity / 100f;
			SharpDX.Direct2D1.AntialiasMode previousMode = RenderTarget.AntialiasMode;
			RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;

			using (SharpDX.Direct2D1.SolidColorBrush buyFill	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, ToColor4(BuyBrush,  Color.FromRgb(38, 166, 154), fillAlpha)))
			using (SharpDX.Direct2D1.SolidColorBrush buyEdge	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, ToColor4(BuyBrush,  Color.FromRgb(38, 166, 154), 0.9f)))
			using (SharpDX.Direct2D1.SolidColorBrush sellFill	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, ToColor4(SellBrush, Color.FromRgb(239, 83, 80), fillAlpha)))
			using (SharpDX.Direct2D1.SolidColorBrush sellEdge	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, ToColor4(SellBrush, Color.FromRgb(239, 83, 80), 0.9f)))
			using (SharpDX.Direct2D1.SolidColorBrush textFill	= new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(1f, 1f, 1f, 1f)))
			using (SharpDX.DirectWrite.TextFormat textFormat	= new SimpleFont("Arial", 9) { Bold = true }.ToDirectWriteTextFormat())
			{
				textFormat.TextAlignment		= SharpDX.DirectWrite.TextAlignment.Center;
				textFormat.ParagraphAlignment	= SharpDX.DirectWrite.ParagraphAlignment.Center;
				textFormat.WordWrapping			= SharpDX.DirectWrite.WordWrapping.NoWrap;

				foreach (Bubble bubble in visible)
				{
					float x = chartControl.GetXByBarIndex(ChartBars, bubble.BarIndex);
					float y = chartScale.GetYByValue(bubble.Price);
					float r = Math.Min(RadiusFor(bubble.Volume), slotRadius);

					SharpDX.Direct2D1.Ellipse ellipse = new SharpDX.Direct2D1.Ellipse(new SharpDX.Vector2(x, y), r, r);
					RenderTarget.FillEllipse(ellipse, bubble.IsBuy ? buyFill : sellFill);
					RenderTarget.DrawEllipse(ellipse, bubble.IsBuy ? buyEdge : sellEdge, 1f);

					if (ShowSizeText && r >= TextMinRadius)
					{
						using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, FormatVolume(bubble.Volume), textFormat, r * 2f, r * 2f))
							RenderTarget.DrawTextLayout(new SharpDX.Vector2(x - r, y - r), layout, textFill, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
					}
				}
			}

			RenderTarget.AntialiasMode = previousMode;
		}

		/// <summary>
		/// Last safety net against a trade landing on the wrong bar (tick data and bar data can come from
		/// slightly different sources): a bubble is only drawn inside its bar's high-low range.
		/// </summary>
		private bool FitsBar(Bubble bubble, Bars bars)
		{
			if (bubble.BarIndex < 0 || bubble.BarIndex >= bars.Count)
				return false;

			double tolerance = TickSize * 0.5;
			return bubble.Price <= bars.GetHigh(bubble.BarIndex) + tolerance
				&& bubble.Price >= bars.GetLow(bubble.BarIndex) - tolerance;
		}

		/// <summary>Keeps only the largest bubbles of each bar. The input is in bar order.</summary>
		private static List<Bubble> KeepLargestPerBar(List<Bubble> source, int perBar)
		{
			List<Bubble> result = new List<Bubble>(source.Count);
			int start = 0;
			while (start < source.Count)
			{
				int end = start;
				while (end < source.Count && source[end].BarIndex == source[start].BarIndex)
					end++;

				List<Bubble> bar = source.GetRange(start, end - start);
				bar.Sort((a, b) => b.Volume.CompareTo(a.Volume));
				result.AddRange(bar.GetRange(0, Math.Min(perBar, bar.Count)));
				start = end;
			}
			return result;
		}

		/// <summary>Radius grows with the square root of the volume, so the bubble's area is proportional to it.</summary>
		private float RadiusFor(double volume)
		{
			double maxRadius = Math.Max(MaxRadius, MinRadius);
			return (float)Math.Max(MinRadius, Math.Min(maxRadius, BubbleScale * Math.Sqrt(volume)));
		}

		private static string FormatVolume(double volume)
		{
			return volume >= 1000 ? (volume / 1000).ToString("0.#") + "K" : volume.ToString("0");
		}

		private static SharpDX.Color4 ToColor4(Brush brush, Color fallback, float alpha)
		{
			Color color = brush is SolidColorBrush solid ? solid.Color : fallback;
			return new SharpDX.Color4(color.R / 255f, color.G / 255f, color.B / 255f, alpha);
		}

		#endregion

		#region Properties

		[Range(1, int.MaxValue)]
		[Display(Name = "Min Print Size", GroupName = "1. Filter", Order = 1, Description = "Smallest print (in contracts, after merging split fills) that gets a bubble.")]
		public int MinPrintSize { get; set; }

		[Range(0, 100)]
		[Display(Name = "Adaptive Filter (x average)", GroupName = "1. Filter", Order = 2, Description = "When above 0, a print must also be this many times bigger than the recent average print, so the filter adapts to quiet and busy markets. 0 = off.")]
		public double AdaptiveMultiplier { get; set; }

		[Range(0, 5000)]
		[Display(Name = "Aggregation Window (ms)", GroupName = "1. Filter", Order = 3, Description = "Consecutive same-side trades arriving within this many milliseconds are merged into one print, so an order filled in many small pieces shows as one bubble.")]
		public int AggregationMs { get; set; }

		[Display(Name = "Merge Sweeps Across Prices", GroupName = "1. Filter", Order = 4, Description = "When on, same-side trades within the window merge even across different prices (an aggressive sweep through several levels), placed at their average price.")]
		public bool MergeAcrossPrices { get; set; }

		[Range(0, 100)]
		[Display(Name = "Max Bubbles Per Bar", GroupName = "1. Filter", Order = 5, Description = "Only the largest bubbles of each bar are drawn, which keeps higher timeframes readable. 0 = all.")]
		public int MaxBubblesPerBar { get; set; }

		[Range(0.1, 20)]
		[Display(Name = "Size Scale", GroupName = "2. Bubbles", Order = 1, Description = "Bubble radius in pixels = Size Scale x square root of the volume.")]
		public double BubbleScale { get; set; }

		[Range(1, 100)]
		[Display(Name = "Min Radius", GroupName = "2. Bubbles", Order = 2)]
		public int MinRadius { get; set; }

		[Range(2, 300)]
		[Display(Name = "Max Radius", GroupName = "2. Bubbles", Order = 3)]
		public int MaxRadius { get; set; }

		[Display(Name = "Fit Inside Bar", GroupName = "2. Bubbles", Order = 4, Description = "Caps the bubble size to the space of one bar so bubbles never cover the neighboring candles. Zoom in horizontally for bigger bubbles.")]
		public bool FitInsideBar { get; set; }

		[Range(5, 100)]
		[Display(Name = "Fill Opacity (%)", GroupName = "2. Bubbles", Order = 5)]
		public int FillOpacity { get; set; }

		[Display(Name = "Show Size Text", GroupName = "2. Bubbles", Order = 6, Description = "Writes the print size inside bubbles that are big enough.")]
		public bool ShowSizeText { get; set; }

		[Range(4, 300)]
		[Display(Name = "Min Radius For Text", GroupName = "2. Bubbles", Order = 7)]
		public int TextMinRadius { get; set; }

		[Range(100, 1000000)]
		[Display(Name = "Max Bubbles Kept", GroupName = "2. Bubbles", Order = 8, Description = "Oldest bubbles are dropped beyond this count to keep memory in check.")]
		public int MaxBubbles { get; set; }

		[XmlIgnore]
		[Display(Name = "Buy Bubbles", GroupName = "3. Colors", Order = 1)]
		public Brush BuyBrush { get; set; }

		[Browsable(false)]
		public string BuyBrushSerializable
		{
			get { return Serialize.BrushToString(BuyBrush); }
			set { BuyBrush = Serialize.StringToBrush(value); }
		}

		[XmlIgnore]
		[Display(Name = "Sell Bubbles", GroupName = "3. Colors", Order = 2)]
		public Brush SellBrush { get; set; }

		[Browsable(false)]
		public string SellBrushSerializable
		{
			get { return Serialize.BrushToString(SellBrush); }
			set { SellBrush = Serialize.StringToBrush(value); }
		}

		#endregion
	}
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private DeepChartBubbles[] cacheDeepChartBubbles;
		public DeepChartBubbles DeepChartBubbles()
		{
			return DeepChartBubbles(Input);
		}

		public DeepChartBubbles DeepChartBubbles(ISeries<double> input)
		{
			if (cacheDeepChartBubbles != null)
				for (int idx = 0; idx < cacheDeepChartBubbles.Length; idx++)
					if (cacheDeepChartBubbles[idx] != null &&  cacheDeepChartBubbles[idx].EqualsInput(input))
						return cacheDeepChartBubbles[idx];
			return CacheIndicator<DeepChartBubbles>(new DeepChartBubbles(), input, ref cacheDeepChartBubbles);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.DeepChartBubbles DeepChartBubbles()
		{
			return indicator.DeepChartBubbles(Input);
		}

		public Indicators.DeepChartBubbles DeepChartBubbles(ISeries<double> input )
		{
			return indicator.DeepChartBubbles(input);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.DeepChartBubbles DeepChartBubbles()
		{
			return indicator.DeepChartBubbles(Input);
		}

		public Indicators.DeepChartBubbles DeepChartBubbles(ISeries<double> input )
		{
			return indicator.DeepChartBubbles(input);
		}
	}
}

#endregion
