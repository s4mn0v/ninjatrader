# CVD (Cumulative Volume Delta) - User Manual

Indicator for NinjaTrader 8. It draws in its own panel below the price.

## 1. What it is

CVD is a running total of aggressive buying minus aggressive selling.

- A contract bought at the ask is an aggressive buy. It adds to the total.
- A contract sold at the bid is an aggressive sell. It subtracts from the total.
- At the reset time the total goes back to 0 and starts again.

Example:

| Trade | Volume | Running total |
|-------|--------|---------------|
| Bought at the ask | 10 | +10 |
| Bought at the ask | 5 | +15 |
| Sold at the bid | 20 | -5 |
| Bought at the ask | 8 | +3 |

When a trade prints between the bid and the ask, or the quote is not usable, the indicator uses the tick rule. A price above the last trade counts as a buy. A price below counts as a sell. An unchanged price keeps the last side.

## 2. Requirements and installation

1. Copy `CumulativeVolumeDelta.cs` into the folder `Documents\NinjaTrader 8\bin\Custom\Indicators`.
2. In NinjaTrader, open the NinjaScript Editor and press F5 to compile. Fix any error before you continue.
3. Open a chart. Open the Indicators window. Select "CVD (Cumulative Volume Delta)" and add it.

Data:

- It uses tick data. Tick Replay is NOT needed. History is read from a 1-tick series (or 1-minute bars, see Delta Source).
- It keeps working while the chart tab is hidden. The code sets `IsSuspendedWhileInactive = false`. Live trades are not replayed later, so a suspended indicator would leave flat bars.
- Because it keeps working in hidden tabs, it uses more CPU. Close the chart tabs you do not use.

## 3. What you see

- **Style.** Candles or a line. In the line style each segment uses the Buying Color when the CVD rose and the Selling Color when it fell.
- **Candle colors.** A light candle (default) means buyers added more in that bar. A gray candle means sellers added more.
- **Wicks.** A wick is the highest and lowest value the total reached inside the bar. You can turn wicks off.
- **Hollow candles.** A hollow candle is an estimated bar. The data for that bar was incomplete. If more than half of the bar volume was not seen as trades, the missing part is estimated from where the bar closed in its range. The info line then shows "hollow bars estimated".
- **Zero line.** A dashed horizontal line at 0, with a "0" label. It shows only when 0 is inside the panel.
- **Reset lines.** Faint dotted vertical lines where each new period starts.
- **Info line (top-left).** Text such as `CVD +1,250    Bar +85    Reset: Session (auto)  |  Tick data`. It shows the current CVD, the delta of the current bar, the reset in use and the data source. The source reads "Tick data" or "1-min approx.".
- **Divergence lines.** An orange line is a bearish divergence. A blue line is a bullish divergence. See section 6.

## 4. The reset

The CVD jumps to 0 when a new period starts. This is normal. It is not an error. Each period is a fresh count. The line style does not draw the jump, it starts a new line.

Custom Reset Time:

- Use it with Reset = CustomTime.
- It is in the chart's time zone.
- The format is HHmm. Example: 930 means 9:30.
- The range is 0 to 2359.

Example for a chart in Colombia time (no daylight saving time in Colombia):

- The New York open is at 930 from early November to mid March.
- The New York open is at 830 the rest of the year.
- The reason is US daylight saving time. You must change the value twice a year.

## 5. Settings

| Group | Setting (as shown) | Default | What it does |
|-------|--------------------|---------|--------------|
| 1. Data | Delta Source | Auto | TickData: every trade is classified by bid/ask (exact). OneMinuteBars: estimated from 1-minute bars (lighter, for higher timeframes). Auto: tick data on charts up to 15 minutes and on tick-based charts, 1-minute bars above that. |
| 1. Data | Reset | Auto | When the CVD starts again from zero. Values: Auto, Session, CustomTime, Week, Month, Never. Auto: every session up to 5-minute charts (and tick-based charts), weekly up to 1 hour, monthly up to 4 hours, never above that. |
| 1. Data | Custom Reset Time (HHmm) | 930 | Used when Reset is CustomTime. In the chart's time zone. 930 = 9:30. Range 0 to 2359. |
| 2. Display | Style | Candles | Candles or Line. |
| 2. Display | Show Wicks | On | Wicks show how far the delta reached inside each bar before the close. Off = bodies only, a cleaner panel. |
| 2. Display | Buying Color | Light gray (235, 235, 235) | Candles or line segments where the CVD rose. |
| 2. Display | Selling Color | Gray (120, 123, 134) | Candles or line segments where the CVD fell. |
| 2. Display | Line Width | 2 | Thickness of the line in the Line style. Range 1 to 6. |
| 2. Display | Show Zero Line | On | Dashed line at zero, with a 0 label, whenever zero is inside the panel. |
| 2. Display | Keep Zero In View | Off | Stretches the panel scale so the zero line is always on screen. The candles get smaller when the CVD is far from zero. Works only if Show Zero Line is on. |
| 2. Display | Show Reset Lines | On | Faint vertical line where each reset period starts. |
| 2. Display | Zero / Reset Line Color | Gray (140, 140, 140) | Color of the zero line, the reset lines and the info line text. |
| 2. Display | Show Info Line | On | Current CVD, this bar's delta and the reset in use, at the top left of the panel. |
| 3. Divergences | Show Divergences | On | Marks confirmed swings where price made a new high (or low) but the CVD did not follow. |
| 3. Divergences | Swing Strength (bars) | 3 | Bars on each side that confirm a swing. The mark appears when the last of them closes. Range 1 to 20. |
| 3. Divergences | Max Bars Between Swings | 60 | Largest distance, in bars, between two swings that are compared. Range 5 to 1000. |
| 3. Divergences | Bearish Divergence | Orange (255, 152, 70) | Color of bearish divergence lines. |
| 3. Divergences | Bullish Divergence | Blue (90, 170, 255) | Color of bullish divergence lines. |

Notes:

- Reset modes Week and Month restart at the first bar of a session on a new week or month.
- The indicator calculates on bar close. There is no setting for this.

## 6. How to read it

The value of the number matters less than whether the CVD follows the price.

- **Agreement.** Price and CVD move in the same direction. The move has real aggressive volume behind it. This supports the trend.
- **Divergence or exhaustion.** Price makes a new high but the CVD makes a lower high. The buyers behind the new high were weaker. The indicator draws an orange line. The mirror case (new price low, higher CVD low) gets a blue line. Only swings in the same reset period are compared. A divergence is a warning, not a signal to trade by itself.
- **Absorption.** The CVD drops hard but the price does not drop. Sellers hit the bid and the price held. Someone is absorbing the selling. The mirror case works for buying.

## 7. Typical use

- **1-minute chart:** Show Wicks on (default). You see the detail inside each bar.
- **5-minute chart:** Show Wicks off. The panel is cleaner.

## 8. Troubleshooting

| Problem | Cause and fix |
|---------|---------------|
| Flat line or hollow candles | The data provider has no tick history for those days, or the live connection dropped. The bars are estimated and drawn hollow. Check your tick data and connection. Reload the chart. |
| The panel scale is far from zero and the candles are tiny | The CVD is far from 0 and the scale follows the candles. Keep Zero In View makes it worse. Turn it off to see the candles bigger. Turn it on if you need to see the zero line. |
| The CVD jumps to zero | It is the reset. A new period started. Check the reset lines and the "Reset:" text in the info line. Change Reset or Custom Reset Time if the time is wrong. |
| Reset at the wrong hour in summer or winter | Custom Reset Time uses the chart's time zone. Change the value when daylight saving time changes (section 4). |
| The chart is slow | The indicator keeps working in hidden chart tabs. Close the tabs you do not use. |

## 9. Limitations

- Bid/ask classification is only as good as the data provider. If the quote is missing, the tick rule is used. It is an approximation.
- With OneMinuteBars the delta is an estimate. The volume of each bar is split by where the bar closed in its range.
- Estimated (hollow) bars are not measured data.
- Live trades are not replayed. If the chart or the connection stops, those trades are lost. The bar is then estimated.
- Divergences are drawn only after the swing is confirmed. They are late by the number of bars in Swing Strength. The indicator keeps a maximum of 500 divergences.
- The CVD is a running total from the reset time. It is not comparable between different periods.

Educational tool. Not financial advice.
