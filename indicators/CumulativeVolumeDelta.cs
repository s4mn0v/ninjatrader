#region Using declarations
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using System.Xml.Serialization;
using NinjaTrader.Cbi;
using NinjaTrader.Data;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;
#endregion

//This namespace holds Indicators in this folder and is required. Do not change it.
namespace NinjaTrader.NinjaScript.Indicators
{
	public enum CvdDeltaSource
	{
		Auto,
		TickData,
		OneMinuteBars
	}

	public enum CvdResetMode
	{
		Auto,
		Session,
		CustomTime,
		Week,
		Month,
		Never
	}

	public enum CvdStyle
	{
		Candles,
		Line
	}

	/// <summary>
	/// Cumulative Volume Delta in its own panel: the running total of aggressive buying minus
	/// aggressive selling, restarted at the start of every reset period. Each trade is classified
	/// by where it printed against the bid/ask (tick rule when the quote isn't usable), and the
	/// candles keep the real intrabar high and low of the running delta. Price/CVD divergences
	/// at confirmed swings are marked in the panel. Historical data comes from a 1-tick series
	/// (or 1-minute bars on higher timeframes), so Tick Replay is not needed; everything is drawn
	/// in OnRender with no drawing objects and nothing touches Chart Trader or orders.
	/// </summary>
	public class CumulativeVolumeDelta : Indicator
	{
		private struct BarFlow
		{
			public double	Delta;		// net aggressive volume of the bar
			public double	MaxRun;		// highest running delta inside the bar, relative to its open
			public double	MinRun;		// lowest running delta inside the bar, relative to its open
			public double	Volume;		// volume of the trades that were actually seen for this bar
			public bool		Estimated;	// part of the bar's delta had to be estimated from the bar itself
			public bool		HasOpen;
			public bool		Finalized;
			public bool		IsReset;
			public int		Period;		// counts the reset periods, so divergences never compare across one
			public double	Open;
			public double	High;
			public double	Low;
			public double	Close;
		}

		private class SwingPoint
		{
			public int		Bar;
			public double	Price;
			public double	Cvd;
		}

		private class Divergence
		{
			public int		BarA;
			public int		BarB;
			public double	CvdA;
			public double	CvdB;
			public bool		IsBearish;
		}

		private const int maxDivergences = 500;

		private readonly object				flowLock	= new object();
		private readonly List<Divergence>	divergences	= new List<Divergence>();
		private BarFlow[]					flows		= new BarFlow[0];
		private int							lastFinalized;
		private SwingPoint						lastSwingHigh;
		private SwingPoint						lastSwingLow;

		// resolved from the Auto settings once the chart's bar type is known
		private bool			useTicks;
		private CvdResetMode	effectiveReset;
		private bool			closeTimeStamps;
		private TimeSpan		primaryBarSpan;
		private TimeSpan		resetOffset;
		private SessionIterator	sessionIterator;

		// trade classification state
		private double	lastTradePrice;
		private int		lastSide;
		private bool?	historicalHasQuotes;
		private bool	isCrypto;
		private int		marketDataBip;

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name						= "CVD (Cumulative Volume Delta)";
				Description					= "Cumulative volume delta in its own panel, from real bid/ask aggression, with divergence marks. No Tick Replay needed.";
				Calculate					= Calculate.OnBarClose;
				IsOverlay					= false;
				DisplayInDataBox			= false;
				DrawOnPricePanel			= false;
				PaintPriceMarkers			= false;
				// live trades arrive through OnMarketData and are not replayed after a suspension, so
				// suspending while the chart tab is hidden would leave those bars flat for good
				IsSuspendedWhileInactive	= false;

				DeltaSource			= CvdDeltaSource.Auto;
				ResetMode			= CvdResetMode.Auto;
				CustomResetTime		= 930;

				Style				= CvdStyle.Candles;
				ShowWicks			= true;
				UpBrush				= new SolidColorBrush(Color.FromRgb(235, 235, 235));
				DownBrush			= new SolidColorBrush(Color.FromRgb(120, 123, 134));
				ZeroLineBrush		= new SolidColorBrush(Color.FromRgb(140, 140, 140));
				UpBrush.Freeze();
				DownBrush.Freeze();
				ZeroLineBrush.Freeze();
				LineWidth			= 2;
				ShowZeroLine		= true;
				KeepZeroInView		= false;
				ShowResetLines		= true;
				ShowHud				= true;

				ShowDivergences		= true;
				DivergenceStrength	= 3;
				DivergenceLookback	= 60;
				BearishBrush		= new SolidColorBrush(Color.FromRgb(255, 152, 70));
				BullishBrush		= new SolidColorBrush(Color.FromRgb(90, 170, 255));
				BearishBrush.Freeze();
				BullishBrush.Freeze();
			}
			else if (State == State.Configure)
			{
				// everything is built from closed bars and live trades; nothing needs intrabar OnBarUpdate calls
				Calculate = Calculate.OnBarClose;

				double chartMinutes = ChartMinutes(BarsPeriod);
				bool intraday = chartMinutes < 0 || chartMinutes <= 15;

				useTicks = DeltaSource == CvdDeltaSource.TickData || (DeltaSource == CvdDeltaSource.Auto && intraday);

				if (ResetMode != CvdResetMode.Auto)
					effectiveReset = ResetMode;
				else if (chartMinutes < 0 || chartMinutes <= 5)
					effectiveReset = CvdResetMode.Session;
				else if (chartMinutes <= 60)
					effectiveReset = CvdResetMode.Week;
				else if (chartMinutes <= 240)
					effectiveReset = CvdResetMode.Month;
				else
					effectiveReset = CvdResetMode.Never;

				if (useTicks)
					AddDataSeries(BarsPeriodType.Tick, 1);
				else
					AddDataSeries(BarsPeriodType.Minute, 1);
			}
			else if (State == State.DataLoaded)
			{
				lock (flowLock)
				{
					flows = new BarFlow[Math.Max(16, BarsArray[0].Count + 16)];
					lastFinalized = -1;
					lastSwingHigh = null;
					lastSwingLow = null;
					divergences.Clear();
				}

				lastTradePrice		= 0;
				lastSide			= 0;
				historicalHasQuotes	= null;
				isCrypto			= Instrument.MasterInstrument.InstrumentType == InstrumentType.CryptoCurrency;
				marketDataBip		= -1;

				BarsPeriod primaryPeriod = BarsArray[0].BarsPeriod;
				closeTimeStamps = BarsArray[0].BarsType.IsTimeBased;
				if (primaryPeriod.BarsPeriodType == BarsPeriodType.Minute)
					primaryBarSpan = TimeSpan.FromMinutes(primaryPeriod.Value);
				else if (primaryPeriod.BarsPeriodType == BarsPeriodType.Second)
					primaryBarSpan = TimeSpan.FromSeconds(primaryPeriod.Value);
				else
					primaryBarSpan = TimeSpan.Zero;

				int hhmm		= Math.Max(0, Math.Min(2359, CustomResetTime));
				resetOffset		= new TimeSpan(Math.Min(23, hhmm / 100), Math.Min(59, hhmm % 100), 0);
				sessionIterator	= new SessionIterator(BarsArray[0]);
			}
		}

		protected override void OnBarUpdate()
		{
			if (BarsInProgress == 0)
			{
				lock (flowLock)
				{
					FinalizeBar(CurrentBar);
					if (ShowDivergences)
						DetectDivergences();
				}
				return;
			}

			if (CurrentBars[1] < 0)
				return;

			if (useTicks)
			{
				// historical trades come from the 1-tick series; live trades come from OnMarketData
				if (State == State.Realtime)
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
			else
			{
				// approximation from 1-minute bars: the volume is split by where the bar closed in its range
				Bars	minute	= BarsArray[1];
				int		index	= CurrentBars[1];
				double	high	= minute.GetHigh(index);
				double	low		= minute.GetLow(index);
				double	close	= minute.GetClose(index);
				double	open	= minute.GetOpen(index);
				double	volume	= ToVolume(minute.GetVolume(index));
				double	range	= high - low;
				double	delta	= range > 0
					? volume * ((close - low) - (high - close)) / range
					: Math.Sign(close - open) * volume;

				// the minute bar is stamped with its close; its trades happened just before that stamp
				lock (flowLock)
					AddVolume(PrimaryBarIndexFor(minute.GetTime(index).AddTicks(-1)), delta, volume);
			}
		}

		protected override void OnMarketData(MarketDataEventArgs e)
		{
			if (!useTicks || State != State.Realtime || e.MarketDataType != MarketDataType.Last)
				return;

			// with two series on the same instrument each trade can be raised once per series; stick to
			// the series the first live trade came from, so every trade is counted exactly once
			if (marketDataBip < 0)
				marketDataBip = BarsInProgress;
			if (BarsInProgress != marketDataBip)
				return;

			ProcessTrade(e.Time, e.Price, ToVolume(e.Volume), e.Bid, e.Ask);
		}

		public override string FormatPriceMarker(double price)
		{
			return price.ToString("#,0");
		}

		#region Delta accumulation

		/// <summary>
		/// A trade at or above the ask was an aggressive buyer, at or below the bid an aggressive seller.
		/// When the quote isn't usable (missing, crossed, or the trade printed between bid and ask) the
		/// tick rule decides: an uptick is a buy, a downtick a sell, an unchanged price keeps the last side.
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

			lock (flowLock)
				AddVolume(PrimaryBarIndexFor(time), side * volume, volume);
		}

		/// <summary>Adds signed volume to a bar and tracks the bar's running high and low. Caller holds flowLock.</summary>
		private void AddVolume(int barIndex, double signedVolume, double tradedVolume)
		{
			if (barIndex < 0)
				return; // the trade fell in a hole in the chart's data

			// a late trade for a bar that already closed goes to the bar that is still open
			if (barIndex <= lastFinalized)
				barIndex = lastFinalized + 1;

			EnsureCapacity(barIndex);
			flows[barIndex].Delta	+= signedVolume;
			flows[barIndex].Volume	+= tradedVolume;
			flows[barIndex].MaxRun	= Math.Max(flows[barIndex].MaxRun, flows[barIndex].Delta);
			flows[barIndex].MinRun	= Math.Min(flows[barIndex].MinRun, flows[barIndex].Delta);
		}

		/// <summary>
		/// Safety net for bars that saw too few trades: a live connection hiccup, or days the data
		/// provider has no tick history for. The missing volume is split by where the bar closed in
		/// its range, so the bar isn't left flat; the bar is flagged and drawn hollow. Caller holds flowLock.
		/// </summary>
		private void FillMissingVolume(int index)
		{
			Bars	primary		= BarsArray[0];
			double	barVolume	= ToVolume(primary.GetVolume(index));
			double	missing		= barVolume - flows[index].Volume;
			if (barVolume <= 0 || missing <= barVolume * 0.5)
				return;

			double high		= primary.GetHigh(index);
			double low		= primary.GetLow(index);
			double close	= primary.GetClose(index);
			double open		= primary.GetOpen(index);
			double range	= high - low;
			double estimate	= range > 0
				? missing * ((close - low) - (high - close)) / range
				: Math.Sign(close - open) * missing;

			flows[index].Delta		+= estimate;
			flows[index].Volume		+= missing;
			flows[index].MaxRun		= Math.Max(flows[index].MaxRun, flows[index].Delta);
			flows[index].MinRun		= Math.Min(flows[index].MinRun, flows[index].Delta);
			flows[index].Estimated	= true;
		}

		/// <summary>
		/// Locks in a closed bar's CVD candle and sets where the next bar starts: at this bar's close,
		/// or at zero when a new reset period begins with it. Caller holds flowLock.
		/// </summary>
		private void FinalizeBar(int index)
		{
			if (index <= lastFinalized)
				return;

			EnsureCapacity(index + 1);
			if (!flows[index].HasOpen)
				SetOpen(index);
			FillMissingVolume(index);

			BarFlow flow	= flows[index];
			flow.Close		= flow.Open + flow.Delta;
			flow.High		= flow.Open + flow.MaxRun;
			flow.Low		= flow.Open + flow.MinRun;
			flow.Finalized	= true;
			flows[index]	= flow;
			lastFinalized	= index;

			// the next bar already exists whenever this one closes, so its reset can be checked now
			if (index + 1 < BarsArray[0].Count)
				SetOpen(index + 1);
		}

		private void SetOpen(int index)
		{
			bool reset = index == 0 || IsResetBar(index);
			flows[index].IsReset	= reset;
			flows[index].Open		= reset ? 0 : flows[index - 1].Close;
			flows[index].Period		= index == 0 ? 0 : flows[index - 1].Period + (reset ? 1 : 0);
			flows[index].HasOpen	= true;
		}

		private bool IsResetBar(int index)
		{
			Bars bars = BarsArray[0];
			switch (effectiveReset)
			{
				case CvdResetMode.Never:
					return false;

				case CvdResetMode.Session:
					return bars.IsFirstBarOfSessionByIndex(index);

				case CvdResetMode.CustomTime:
				{
					// bars are stamped with their close, so a bar stamped exactly at the reset time still
					// belongs to the period before it
					DateTime previous	= bars.GetTime(index - 1) - resetOffset - TimeSpan.FromTicks(1);
					DateTime current	= bars.GetTime(index) - resetOffset - TimeSpan.FromTicks(1);
					return previous.Date != current.Date;
				}

				case CvdResetMode.Week:
				case CvdResetMode.Month:
				{
					if (!bars.IsFirstBarOfSessionByIndex(index))
						return false;

					DateTime previous	= sessionIterator.GetTradingDay(bars.GetTime(index - 1));
					DateTime current	= sessionIterator.GetTradingDay(bars.GetTime(index));
					if (effectiveReset == CvdResetMode.Month)
						return previous.Month != current.Month || previous.Year != current.Year;
					return WeekStart(previous) != WeekStart(current);
				}

				default:
					return false;
			}
		}

		private static DateTime WeekStart(DateTime day)
		{
			return day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));
		}

		private void EnsureCapacity(int index)
		{
			if (index >= flows.Length)
				Array.Resize(ref flows, Math.Max(index + 1, flows.Length * 2));
		}

		/// <summary>
		/// Index of the primary bar a trade belongs to. A time-based bar is stamped with its close and
		/// holds the trades before that stamp; a tick-based bar is stamped with its last trade. Returns
		/// -1 for a trade in a hole in the chart's data, and Count for one whose bar doesn't exist yet.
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

			if (primaryBarSpan > TimeSpan.Zero && time < primary.GetTime(low) - primaryBarSpan)
				return -1;

			return low;
		}

		private double ToVolume(long rawVolume)
		{
			return isCrypto ? Core.Globals.ToCryptocurrencyVolume(rawVolume) : rawVolume;
		}

		private static double ChartMinutes(BarsPeriod period)
		{
			if (period == null)
				return -1;

			switch (period.BarsPeriodType)
			{
				case BarsPeriodType.Second:	return period.Value / 60.0;
				case BarsPeriodType.Minute:	return period.Value;
				case BarsPeriodType.Day:	return period.Value * 1440.0;
				case BarsPeriodType.Week:	return period.Value * 10080.0;
				case BarsPeriodType.Month:	return period.Value * 43200.0;
				case BarsPeriodType.Year:	return period.Value * 525600.0;
				default:					return -1; // tick, volume, range and other tick-based bars
			}
		}

		#endregion

		#region Divergences

		/// <summary>
		/// At each confirmed swing, compares price and CVD with the previous swing of the same kind in
		/// the same reset period: a higher price high with a lower CVD high means the buying behind the
		/// new high was weaker (bearish); a lower price low with a higher CVD low means the selling was
		/// weaker (bullish). Caller holds flowLock.
		/// </summary>
		private void DetectDivergences()
		{
			int s = DivergenceStrength;
			if (CurrentBar < 2 * s)
				return;

			int pivot = CurrentBar - s;
			if (IsSwing(s, true))
				lastSwingHigh = CheckSwing(lastSwingHigh, pivot, High[s], CvdAtSwing(pivot, true), true);
			if (IsSwing(s, false))
				lastSwingLow = CheckSwing(lastSwingLow, pivot, Low[s], CvdAtSwing(pivot, false), false);
		}

		/// <summary>The CVD a swing is compared by: the extreme that is actually drawn (wick, body or line).</summary>
		private double CvdAtSwing(int index, bool isHigh)
		{
			BarFlow flow = flows[index];
			if (Style == CvdStyle.Line)
				return flow.Close;
			if (ShowWicks)
				return isHigh ? flow.High : flow.Low;
			return isHigh ? Math.Max(flow.Open, flow.Close) : Math.Min(flow.Open, flow.Close);
		}

		/// <summary>A swing high is above the bars on its left and not exceeded by the bars on its right (mirrored for lows).</summary>
		private bool IsSwing(int s, bool isHigh)
		{
			double pivot = isHigh ? High[s] : Low[s];
			for (int i = 1; i <= s; i++)
			{
				double left		= isHigh ? High[s + i] : Low[s + i];
				double right	= isHigh ? High[s - i] : Low[s - i];
				if (isHigh ? (left >= pivot || right > pivot) : (left <= pivot || right < pivot))
					return false;
			}
			return true;
		}

		private SwingPoint CheckSwing(SwingPoint previous, int pivot, double price, double cvd, bool isHigh)
		{
			if (previous != null
				&& flows[previous.Bar].Period == flows[pivot].Period
				&& pivot - previous.Bar <= DivergenceLookback)
			{
				bool diverges = isHigh
					? price > previous.Price && cvd < previous.Cvd
					: price < previous.Price && cvd > previous.Cvd;

				if (diverges)
				{
					divergences.Add(new Divergence { BarA = previous.Bar, BarB = pivot, CvdA = previous.Cvd, CvdB = cvd, IsBearish = isHigh });
					if (divergences.Count > maxDivergences)
						divergences.RemoveRange(0, divergences.Count - maxDivergences);
				}
			}

			return new SwingPoint { Bar = pivot, Price = price, Cvd = cvd };
		}

		#endregion

		#region Rendering

		/// <summary>The CVD candle of a bar: stored once the bar closed, computed live while it is forming. Caller holds flowLock.</summary>
		private bool TryGetCandle(int index, out double open, out double high, out double low, out double close)
		{
			open = high = low = close = 0;
			if (index < 0 || index >= flows.Length)
				return false;

			BarFlow flow = flows[index];
			if (flow.Finalized)
			{
				open	= flow.Open;
				high	= flow.High;
				low		= flow.Low;
				close	= flow.Close;
				return true;
			}

			if (!flow.HasOpen)
				return false;

			open	= flow.Open;
			high	= flow.Open + flow.MaxRun;
			low		= flow.Open + flow.MinRun;
			close	= flow.Open + flow.Delta;
			return true;
		}

		public override void OnCalculateMinMax()
		{
			base.OnCalculateMinMax();

			if (ChartBars == null || ChartBars.Count == 0)
				return;

			double min = double.MaxValue;
			double max = double.MinValue;
			lock (flowLock)
			{
				int last = Math.Min(ChartBars.ToIndex, ChartBars.Count - 1);
				for (int i = Math.Max(0, ChartBars.FromIndex); i <= last; i++)
				{
					double open, high, low, close;
					if (!TryGetCandle(i, out open, out high, out low, out close))
						continue;
					if (Style == CvdStyle.Line)
						high = low = close;
					else if (!ShowWicks)
					{
						high	= Math.Max(open, close);
						low		= Math.Min(open, close);
					}
					min = Math.Min(min, low);
					max = Math.Max(max, high);
				}
			}

			if (min > max)
			{
				MinValue = -1;
				MaxValue = 1;
				return;
			}

			// optionally stretch the scale so the zero line never leaves the panel
			if (ShowZeroLine && KeepZeroInView)
			{
				min = Math.Min(min, 0);
				max = Math.Max(max, 0);
			}

			// a little headroom so the candles and divergence dots don't touch the panel edges
			double pad = Math.Max(1, (max - min) * 0.05);
			MinValue = min - pad;
			MaxValue = max + pad;
		}

		protected override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			base.OnRender(chartControl, chartScale);

			if (IsInHitTest || ChartBars == null || ChartBars.Count == 0)
				return;

			int from	= Math.Max(0, ChartBars.FromIndex);
			int to		= Math.Min(ChartBars.ToIndex, ChartBars.Count - 1);
			if (to < from)
				return;

			// copy what is on screen under the lock, draw after releasing it
			int			count		= to - from + 1;
			double[]	opens		= new double[count];
			double[]	highs		= new double[count];
			double[]	lows		= new double[count];
			double[]	closes		= new double[count];
			bool[]		valid		= new bool[count];
			bool[]		resets		= new bool[count];
			bool[]		estimated	= new bool[count];
			bool		anyEstimated	= false;
			List<Divergence> visibleDivergences = new List<Divergence>();
			double		hudCvd		= 0;
			double		hudDelta	= 0;
			bool		hasHud		= false;

			lock (flowLock)
			{
				for (int i = 0; i < count; i++)
				{
					valid[i]		= TryGetCandle(from + i, out opens[i], out highs[i], out lows[i], out closes[i]);
					resets[i]		= valid[i] && flows[from + i].IsReset && from + i > 0;
					estimated[i]	= valid[i] && flows[from + i].Estimated;
					anyEstimated	|= estimated[i];
				}

				foreach (Divergence divergence in divergences)
					if (divergence.BarB >= from && divergence.BarA <= to)
						visibleDivergences.Add(divergence);

				for (int i = ChartBars.Count - 1; i >= Math.Max(0, ChartBars.Count - 3); i--)
				{
					double open, high, low, close;
					if (TryGetCandle(i, out open, out high, out low, out close))
					{
						hudCvd		= close;
						hudDelta	= close - open;
						hasHud		= true;
						break;
					}
				}
			}

			SharpDX.Direct2D1.AntialiasMode previousMode = RenderTarget.AntialiasMode;

			using (SharpDX.Direct2D1.Brush upBrush		= UpBrush.ToDxBrush(RenderTarget))
			using (SharpDX.Direct2D1.Brush downBrush	= DownBrush.ToDxBrush(RenderTarget))
			using (SharpDX.Direct2D1.Brush zeroBrush	= ZeroLineBrush.ToDxBrush(RenderTarget, 0.75f))
			using (SharpDX.Direct2D1.Brush resetBrush	= ZeroLineBrush.ToDxBrush(RenderTarget, 0.3f))
			using (SharpDX.Direct2D1.Brush textBrush	= ZeroLineBrush.ToDxBrush(RenderTarget, 0.9f))
			using (SharpDX.Direct2D1.StrokeStyle dotted	= new SharpDX.Direct2D1.StrokeStyle(Core.Globals.D2DFactory,
				new SharpDX.Direct2D1.StrokeStyleProperties { DashStyle = SharpDX.Direct2D1.DashStyle.Dot }))
			using (SharpDX.Direct2D1.StrokeStyle dashed	= new SharpDX.Direct2D1.StrokeStyle(Core.Globals.D2DFactory,
				new SharpDX.Direct2D1.StrokeStyleProperties { DashStyle = SharpDX.Direct2D1.DashStyle.Dash }))
			{
				float panelTop		= ChartPanel.Y;
				float panelBottom	= ChartPanel.Y + ChartPanel.H;
				float panelLeft		= ChartPanel.X;
				float panelRight	= ChartPanel.X + ChartPanel.W;

				// zero line and reset separators, drawn crisp and faint behind everything else
				RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.Aliased;

				if (ShowZeroLine && chartScale.MinValue <= 0 && chartScale.MaxValue >= 0)
				{
					float zeroY = chartScale.GetYByValue(0);
					RenderTarget.DrawLine(new SharpDX.Vector2(panelLeft, zeroY), new SharpDX.Vector2(panelRight, zeroY), zeroBrush, 1f, dashed);

					using (SharpDX.DirectWrite.TextFormat zeroFormat = new SimpleFont("Arial", 10).ToDirectWriteTextFormat())
					using (SharpDX.DirectWrite.TextLayout zeroLabel = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, "0", zeroFormat, 20f, 14f))
						RenderTarget.DrawTextLayout(new SharpDX.Vector2(panelLeft + 4f, zeroY - 15f), zeroLabel, zeroBrush);
				}

				float halfDistance = chartControl.Properties.BarDistance / 2f;
				if (ShowResetLines)
				{
					for (int i = 0; i < count; i++)
					{
						if (!resets[i])
							continue;
						float x = chartControl.GetXByBarIndex(ChartBars, from + i) - halfDistance;
						RenderTarget.DrawLine(new SharpDX.Vector2(x, panelTop), new SharpDX.Vector2(x, panelBottom), resetBrush, 1f, dotted);
					}
				}

				if (Style == CvdStyle.Candles)
				{
					float bodyWidth = Math.Max(1f, chartControl.GetBarPaintWidth(ChartBars));
					for (int i = 0; i < count; i++)
					{
						if (!valid[i])
							continue;

						float	x		= chartControl.GetXByBarIndex(ChartBars, from + i);
						float	yHigh	= chartScale.GetYByValue(highs[i]);
						float	yLow	= chartScale.GetYByValue(lows[i]);
						float	yOpen	= chartScale.GetYByValue(opens[i]);
						float	yClose	= chartScale.GetYByValue(closes[i]);
						SharpDX.Direct2D1.Brush brush = closes[i] >= opens[i] ? upBrush : downBrush;

						if (ShowWicks)
							RenderTarget.DrawLine(new SharpDX.Vector2(x, yHigh), new SharpDX.Vector2(x, yLow), brush, 1f);

						// estimated bars are drawn hollow, so they are never mistaken for measured ones
						SharpDX.RectangleF body = new SharpDX.RectangleF(x - bodyWidth / 2f, Math.Min(yOpen, yClose), bodyWidth, Math.Max(1f, Math.Abs(yClose - yOpen)));
						if (estimated[i])
							RenderTarget.DrawRectangle(body, brush, 1f);
						else
							RenderTarget.FillRectangle(body, brush);
					}
				}
				else
				{
					RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;
					SharpDX.Vector2? previous = null;
					double previousValue = 0;
					for (int i = 0; i < count; i++)
					{
						if (!valid[i])
						{
							previous = null;
							continue;
						}

						// a reset starts a new line instead of drawing a jump back to zero
						SharpDX.Vector2 point = new SharpDX.Vector2(chartControl.GetXByBarIndex(ChartBars, from + i), chartScale.GetYByValue(closes[i]));
						if (previous.HasValue && !resets[i])
							RenderTarget.DrawLine(previous.Value, point, closes[i] >= previousValue ? upBrush : downBrush, LineWidth);
						previous		= point;
						previousValue	= closes[i];
					}
				}

				if (ShowDivergences && visibleDivergences.Count > 0)
					DrawDivergences(chartControl, chartScale, visibleDivergences);

				if (ShowHud && hasHud)
					DrawHud(hudCvd, hudDelta, anyEstimated, upBrush, downBrush, textBrush);
			}

			RenderTarget.AntialiasMode = previousMode;
		}

		private void DrawDivergences(ChartControl chartControl, ChartScale chartScale, List<Divergence> visible)
		{
			RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;

			using (SharpDX.Direct2D1.Brush bearish = BearishBrush.ToDxBrush(RenderTarget))
			using (SharpDX.Direct2D1.Brush bullish = BullishBrush.ToDxBrush(RenderTarget))
			{
				foreach (Divergence divergence in visible)
				{
					SharpDX.Direct2D1.Brush brush = divergence.IsBearish ? bearish : bullish;
					SharpDX.Vector2 a = new SharpDX.Vector2(chartControl.GetXByBarIndex(ChartBars, divergence.BarA), chartScale.GetYByValue(divergence.CvdA));
					SharpDX.Vector2 b = new SharpDX.Vector2(chartControl.GetXByBarIndex(ChartBars, divergence.BarB), chartScale.GetYByValue(divergence.CvdB));

					RenderTarget.DrawLine(a, b, brush, 1.5f);
					RenderTarget.FillEllipse(new SharpDX.Direct2D1.Ellipse(a, 2.5f, 2.5f), brush);
					RenderTarget.FillEllipse(new SharpDX.Direct2D1.Ellipse(b, 4f, 4f), brush);
				}
			}
		}

		/// <summary>One quiet line at the top left of the panel: current CVD, this bar's delta and the reset in use.</summary>
		private void DrawHud(double cvd, double barDelta, bool anyEstimated, SharpDX.Direct2D1.Brush upBrush, SharpDX.Direct2D1.Brush downBrush, SharpDX.Direct2D1.Brush mutedBrush)
		{
			string resetText	= "Reset: " + ResetName(effectiveReset) + (ResetMode == CvdResetMode.Auto ? " (auto)" : string.Empty);
			string sourceText	= (useTicks ? "Tick data" : "1-min approx.") + (anyEstimated ? "  |  hollow bars estimated" : string.Empty);

			using (SharpDX.DirectWrite.TextFormat format = new SimpleFont("Arial", 11).ToDirectWriteTextFormat())
			{
				format.WordWrapping = SharpDX.DirectWrite.WordWrapping.NoWrap;

				float x = ChartPanel.X + 6f;
				float y = ChartPanel.Y + 4f;
				x += DrawHudText("CVD ", format, x, y, mutedBrush);
				x += DrawHudText(cvd.ToString("+#,0;-#,0;0"), format, x, y, cvd >= 0 ? upBrush : downBrush);
				x += DrawHudText("    Bar ", format, x, y, mutedBrush);
				x += DrawHudText(barDelta.ToString("+#,0;-#,0;0"), format, x, y, barDelta >= 0 ? upBrush : downBrush);
				DrawHudText("    " + resetText + "  |  " + sourceText, format, x, y, mutedBrush);
			}
		}

		private float DrawHudText(string text, SharpDX.DirectWrite.TextFormat format, float x, float y, SharpDX.Direct2D1.Brush brush)
		{
			using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, format, 1000f, 20f))
			{
				RenderTarget.DrawTextLayout(new SharpDX.Vector2(x, y), layout, brush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				return layout.Metrics.WidthIncludingTrailingWhitespace;
			}
		}

		private static string ResetName(CvdResetMode mode)
		{
			switch (mode)
			{
				case CvdResetMode.Session:		return "Session";
				case CvdResetMode.CustomTime:	return "Custom time";
				case CvdResetMode.Week:			return "Week";
				case CvdResetMode.Month:		return "Month";
				case CvdResetMode.Never:		return "Never";
				default:						return mode.ToString();
			}
		}

		#endregion

		#region Properties

		[Display(Name = "Delta Source", GroupName = "1. Data", Order = 1, Description = "TickData: every trade classified by bid/ask (exact). OneMinuteBars: estimated from 1-minute bars (lighter, for higher timeframes). Auto: tick data on charts up to 15 minutes and tick-based charts, 1-minute bars above that.")]
		public CvdDeltaSource DeltaSource { get; set; }

		[Display(Name = "Reset", GroupName = "1. Data", Order = 2, Description = "When the CVD starts again from zero. Auto: every session up to 5-minute charts, weekly up to 1 hour, monthly up to 4 hours, never above that.")]
		public CvdResetMode ResetMode { get; set; }

		[Range(0, 2359)]
		[Display(Name = "Custom Reset Time (HHmm)", GroupName = "1. Data", Order = 3, Description = "Used when Reset is CustomTime, in the chart's time zone. 930 = 9:30.")]
		public int CustomResetTime { get; set; }

		[Display(Name = "Style", GroupName = "2. Display", Order = 1)]
		public CvdStyle Style { get; set; }

		[Display(Name = "Show Wicks", GroupName = "2. Display", Order = 2, Description = "Wicks show how far the delta reached inside each bar before the close. Off = bodies only, a cleaner panel.")]
		public bool ShowWicks { get; set; }

		[XmlIgnore]
		[Display(Name = "Buying Color", GroupName = "2. Display", Order = 3, Description = "Candles or line segments where the CVD rose.")]
		public Brush UpBrush { get; set; }

		[Browsable(false)]
		public string UpBrushSerializable
		{
			get { return Serialize.BrushToString(UpBrush); }
			set { UpBrush = Serialize.StringToBrush(value); }
		}

		[XmlIgnore]
		[Display(Name = "Selling Color", GroupName = "2. Display", Order = 4, Description = "Candles or line segments where the CVD fell.")]
		public Brush DownBrush { get; set; }

		[Browsable(false)]
		public string DownBrushSerializable
		{
			get { return Serialize.BrushToString(DownBrush); }
			set { DownBrush = Serialize.StringToBrush(value); }
		}

		[Range(1, 6)]
		[Display(Name = "Line Width", GroupName = "2. Display", Order = 5, Description = "Used by the Line style.")]
		public int LineWidth { get; set; }

		[Display(Name = "Show Zero Line", GroupName = "2. Display", Order = 6, Description = "Dashed line at zero, with a 0 label, whenever zero is inside the panel.")]
		public bool ShowZeroLine { get; set; }

		[Display(Name = "Keep Zero In View", GroupName = "2. Display", Order = 7, Description = "Stretches the panel's scale so the zero line is always on screen. The candles get smaller when the CVD is far from zero.")]
		public bool KeepZeroInView { get; set; }

		[Display(Name = "Show Reset Lines", GroupName = "2. Display", Order = 8, Description = "Faint vertical line where each reset period starts.")]
		public bool ShowResetLines { get; set; }

		[XmlIgnore]
		[Display(Name = "Zero / Reset Line Color", GroupName = "2. Display", Order = 9)]
		public Brush ZeroLineBrush { get; set; }

		[Browsable(false)]
		public string ZeroLineBrushSerializable
		{
			get { return Serialize.BrushToString(ZeroLineBrush); }
			set { ZeroLineBrush = Serialize.StringToBrush(value); }
		}

		[Display(Name = "Show Info Line", GroupName = "2. Display", Order = 10, Description = "Current CVD, this bar's delta and the reset in use, at the top left of the panel.")]
		public bool ShowHud { get; set; }

		[Display(Name = "Show Divergences", GroupName = "3. Divergences", Order = 1, Description = "Marks confirmed swings where price made a new high (or low) but the CVD did not follow.")]
		public bool ShowDivergences { get; set; }

		[Range(1, 20)]
		[Display(Name = "Swing Strength (bars)", GroupName = "3. Divergences", Order = 2, Description = "Bars on each side that confirm a swing. The mark appears when the last of them closes.")]
		public int DivergenceStrength { get; set; }

		[Range(5, 1000)]
		[Display(Name = "Max Bars Between Swings", GroupName = "3. Divergences", Order = 3)]
		public int DivergenceLookback { get; set; }

		[XmlIgnore]
		[Display(Name = "Bearish Divergence", GroupName = "3. Divergences", Order = 4)]
		public Brush BearishBrush { get; set; }

		[Browsable(false)]
		public string BearishBrushSerializable
		{
			get { return Serialize.BrushToString(BearishBrush); }
			set { BearishBrush = Serialize.StringToBrush(value); }
		}

		[XmlIgnore]
		[Display(Name = "Bullish Divergence", GroupName = "3. Divergences", Order = 5)]
		public Brush BullishBrush { get; set; }

		[Browsable(false)]
		public string BullishBrushSerializable
		{
			get { return Serialize.BrushToString(BullishBrush); }
			set { BullishBrush = Serialize.StringToBrush(value); }
		}

		#endregion
	}
}

#region NinjaScript generated code. Neither change nor remove.

namespace NinjaTrader.NinjaScript.Indicators
{
	public partial class Indicator : NinjaTrader.Gui.NinjaScript.IndicatorRenderBase
	{
		private CumulativeVolumeDelta[] cacheCumulativeVolumeDelta;
		public CumulativeVolumeDelta CumulativeVolumeDelta()
		{
			return CumulativeVolumeDelta(Input);
		}

		public CumulativeVolumeDelta CumulativeVolumeDelta(ISeries<double> input)
		{
			if (cacheCumulativeVolumeDelta != null)
				for (int idx = 0; idx < cacheCumulativeVolumeDelta.Length; idx++)
					if (cacheCumulativeVolumeDelta[idx] != null &&  cacheCumulativeVolumeDelta[idx].EqualsInput(input))
						return cacheCumulativeVolumeDelta[idx];
			return CacheIndicator<CumulativeVolumeDelta>(new CumulativeVolumeDelta(), input, ref cacheCumulativeVolumeDelta);
		}
	}
}

namespace NinjaTrader.NinjaScript.MarketAnalyzerColumns
{
	public partial class MarketAnalyzerColumn : MarketAnalyzerColumnBase
	{
		public Indicators.CumulativeVolumeDelta CumulativeVolumeDelta()
		{
			return indicator.CumulativeVolumeDelta(Input);
		}

		public Indicators.CumulativeVolumeDelta CumulativeVolumeDelta(ISeries<double> input )
		{
			return indicator.CumulativeVolumeDelta(input);
		}
	}
}

namespace NinjaTrader.NinjaScript.Strategies
{
	public partial class Strategy : NinjaTrader.Gui.NinjaScript.StrategyRenderBase
	{
		public Indicators.CumulativeVolumeDelta CumulativeVolumeDelta()
		{
			return indicator.CumulativeVolumeDelta(Input);
		}

		public Indicators.CumulativeVolumeDelta CumulativeVolumeDelta(ISeries<double> input )
		{
			return indicator.CumulativeVolumeDelta(input);
		}
	}
}

#endregion
