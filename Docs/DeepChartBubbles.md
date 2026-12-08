# Deep Chart Bubbles

## 1. What it is

Deep Chart Bubbles draws a bubble on the price panel for each large aggressive trade. An aggressive trade is a market order.

- Green/teal bubble: the trade was bought at the ask. The buyer was aggressive.
- Red bubble: the trade was sold at the bid. The seller was aggressive.
- The bubble gets bigger when the trade has more contracts.
- The number inside the bubble is the contract count. Counts of 1000 or more show as "K" (for example, 1.5K).
- Each bubble sits at the price of the trade, on the candle where the trade happened.

## 2. Requirements and installation

Installation:

1. Put `DeepChartBubbles.cs` in the folder `Documents\NinjaTrader 8\bin\Custom\Indicators`.
2. In NinjaTrader, open the NinjaScript Editor and press F5 to compile.
3. Open a chart. Right-click it and choose Indicators. Select "Deep Chart Bubbles" and add it.

Data:

- Past bubbles are built from a 1-tick data series. The indicator adds this series by itself.
- New bubbles come from live market data (the last trades).
- Tick Replay is NOT needed.
- Daily, weekly, monthly and yearly charts are not supported. The indicator draws nothing on them.

CPU use:

- The indicator keeps working when its chart tab is hidden. In the code, `IsSuspendedWhileInactive` is set to false.
- Close chart tabs that you do not use. This saves CPU.

## 3. How a "print" is built

A print is one or more trades that the indicator treats as one order.

1. Each trade is classified. A trade at or above the ask is a buy. A trade at or below the bid is a sell. If the bid and ask are not usable, the indicator uses the tick rule: a higher price is a buy, a lower price is a sell, and the same price keeps the last side.
2. Trades on the same side that arrive within the **Aggregation Window (ms)** are merged into one print. By default they must also have the same price.
3. If **Merge Sweeps Across Prices** is on, the trades merge even when the prices differ. The bubble is drawn at the average price, weighted by volume.
4. When the print is finished, it must pass the filters to get a bubble:
   - **Min Print Size**: the print must have at least this many contracts.
   - **Adaptive Filter (x average)**: if above 0, the print must also be this many times bigger than the recent average print. The average follows about the last 500 prints.
5. **Max Bubbles Per Bar** keeps only the largest bubbles of each bar. The others are hidden.

Also, a bubble is drawn only if its price is inside the high-low range of its bar.

## 4. Settings

| Group | Setting (as shown) | Default | What it does |
|---|---|---|---|
| 1. Filter | Min Print Size | 10 | Smallest print, in contracts, that gets a bubble. This is counted after split fills are merged. Range: 1 or more. |
| 1. Filter | Adaptive Filter (x average) | 5 | A print must also be this many times bigger than the recent average print. It adapts to quiet and busy markets. 0 = off. Range: 0 to 100. |
| 1. Filter | Aggregation Window (ms) | 100 | Same-side trades that arrive within this many milliseconds merge into one print. Range: 0 to 5000. |
| 1. Filter | Merge Sweeps Across Prices | Off | When on, same-side trades in the window merge even at different prices (a sweep through several levels). The bubble is placed at the average price. |
| 1. Filter | Max Bubbles Per Bar | 3 | Only the largest bubbles of each bar are drawn. This keeps higher timeframes readable. 0 = all. Range: 0 to 100. |
| 2. Bubbles | Size Scale | 1.5 | Bubble radius in pixels = Size Scale x square root of the volume. Range: 0.1 to 20. |
| 2. Bubbles | Min Radius | 4 | Smallest bubble radius, in pixels. Range: 1 to 100. |
| 2. Bubbles | Max Radius | 40 | Largest bubble radius, in pixels. Range: 2 to 300. |
| 2. Bubbles | Fit Inside Bar | On | Limits the bubble size to the space of one bar, so bubbles do not cover the neighboring candles. Zoom in horizontally to get bigger bubbles. |
| 2. Bubbles | Fill Opacity (%) | 45 | How solid the bubble color is. Range: 5 to 100. |
| 2. Bubbles | Show Size Text | On | Writes the print size inside bubbles that are big enough. |
| 2. Bubbles | Min Radius For Text | 9 | A bubble needs at least this radius, in pixels, to show its number. Range: 4 to 300. |
| 2. Bubbles | Max Bubbles Kept | 20000 | The indicator drops the oldest bubbles beyond this count. This keeps memory use low. Range: 100 to 1000000. |
| 3. Colors | Buy Bubbles | Teal (RGB 38, 166, 154) | Color of bubbles for aggressive buys. |
| 3. Colors | Sell Bubbles | Red (RGB 239, 83, 80) | Color of bubbles for aggressive sells. |

## 5. How to read it

A bubble shows urgency. It does not show direction by itself.

- Big bubble and the price continues in the same direction: the aggressive side won.
- Big bubbles and the price does not move: this is absorption. A patient side (limit orders) took the aggressive orders.
- Many bubbles when the price sweeps a liquidity zone: stop orders are probably being triggered.
- Ignore bubbles that are far from your levels. They are noise for your plan.

## 6. Recommended setups

- 1-minute chart: raise **Min Print Size** (for example, 50) and set **Max Bubbles Per Bar** to 2.
- Keep **Fit Inside Bar** on. Bubbles then stay inside their own candle.
- Start with the defaults on a new instrument. Then change one setting at a time. Contract counts differ between instruments, so a good Min Print Size for one may be wrong for another.

## 7. Troubleshooting

| Problem | What to do |
|---|---|
| Too many bubbles | Raise Min Print Size. Raise Adaptive Filter (x average). Lower Max Bubbles Per Bar. |
| No bubbles | Lower Min Print Size. Set Adaptive Filter (x average) to 0. Check that the chart is not daily or longer. |
| Bubbles outside the candles or covering other candles | Turn on Fit Inside Bar. Lower Max Radius or Size Scale. |
| Numbers do not show | Turn on Show Size Text. Lower Min Radius For Text or raise Size Scale. |
| Chart is slow | Lower Max Bubbles Kept. Lower Max Bubbles Per Bar. Close hidden chart tabs. |

## 8. Limitations

- It does not work on daily, weekly, monthly or yearly charts.
- Old bubbles depend on the tick history from your data provider. If the provider has no bid/ask with old ticks, the tick rule classifies the trades. It can be wrong sometimes.
- The first trades after loading cannot be classified, so they get no bubble.
- A trade is a market order only in a general sense. The indicator guesses the side from the bid and ask. It does not see order IDs.
- The indicator keeps only the newest bubbles (see Max Bubbles Kept).
- It does not place orders and does not give signals.

Educational tool. Not financial advice.
