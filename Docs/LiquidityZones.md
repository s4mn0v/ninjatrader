# Liquidity Zones - User Manual

## 1. What it is

Liquidity Zones is a NinjaTrader 8 indicator. It draws on the price panel.

It finds swing highs and swing lows. It marks each one as a zone where stop orders are likely to wait.

- Above a swing high: stop orders of traders who sold (short). They are buy stops.
- Below a swing low: stop orders of traders who bought (long). They are sell stops.

The zone color shows how strong the swing bar was. The bar is compared with the recent bars.

- Blue = weak.
- Yellow = medium.
- Red = strong.

Strong zones also get thicker lines.

## 2. Requirements and installation

1. Copy `LiquidityZones.cs` into the folder `Documents\NinjaTrader 8\bin\Custom\Indicators`.
2. In NinjaTrader, open the NinjaScript Editor. Press **F5** to compile.
3. Open a chart. Open the Indicators window. Add **Liquidity Zones**.

Notes:

- Tick Replay is not needed. The indicator works on closed bars only.
- A zone appears only after the confirming bars close. The number of bars is **Swing Strength (bars)**, counted on the right side of the swing.
- Because of this, a zone is never redrawn or moved. It does not repaint.

## 3. What you see

- **A line** at the swing price. A strong zone has a thicker line.
- **A band** beyond the swing price (optional). Its height is **Zone Height (x ATR)** times the ATR. Set it to 0 to see only the line.
- **Extension to the right.** An untouched zone reaches past the last bar. The length is **Extend Right (bars)**.
- **Price labels** (optional). They show the swing price.
- **A legend** (optional). It is a color scale on the right edge of the chart. "Strong" is at the top. "Weak" is at the bottom.

What happens when price trades through a zone is set by **When Swept**:

- **Remove**: the zone disappears.
- **Fade**: the zone stops at that bar. It stays on the chart with low opacity.
- **Keep**: the zone is not changed.

A zone counts as swept when price reaches the far edge of the band.

## 4. Settings

| Group | Setting (as shown) | Default | What it does |
|---|---|---|---|
| 1. Swings | Swing Strength (bars) | 1 | Bars on each side that confirm a swing high or low (range 1 to 20). The zone is drawn when the last of those bars closes. With 1, it is drawn right after the next candle closes. |
| 2. Strength | Strength Source | Volatility | What makes a zone strong. Options: **Volatility** (range of the swing candle), **Volume** (volume of the swing candle), **VolatilityTimesVolume** (range multiplied by volume). |
| 2. Strength | Strength Lookback (bars) | 400 | The swing candle is ranked against this many recent bars. The rank decides if it is weak or strong (range 20 to 5000). |
| 2. Strength | Min Strength (%) | 0 | Zones weaker than this rank are not drawn. 0 = draw all (range 0 to 100). |
| 3. Zones | ATR Period | 100 | Period of the ATR used to size the band (range 1 to 1000). |
| 3. Zones | Zone Height (x ATR) | 0.1 | Height of the band beyond the swing, as a fraction of the ATR. 0 = line only (range 0 to 5). With a band, the minimum height is one tick. |
| 3. Zones | When Swept | Remove | What happens when price trades through a zone. Options: **Remove**, **Fade**, **Keep**. |
| 3. Zones | Extend Right (bars) | 10 | How far untouched zones reach past the last bar (range 0 to 500). |
| 3. Zones | Max Zone Age (bars) | 500 | Zones older than this are removed. 0 = never (range 0 to 100000). |
| 3. Zones | Max Zones | 300 | When there are more zones than this, the oldest are dropped (range 10 to 5000). |
| 4. Display | Weak Color | Blue (66, 135, 245) | Color of the weakest zones. |
| 4. Display | Medium Color | Yellow (245, 197, 66) | Color of medium zones. |
| 4. Display | Strong Color | Red (255, 59, 48) | Color of the strongest zones. |
| 4. Display | Max Line Width | 3 | Line width of the strongest zones. The weakest get 1 (range 1 to 8). |
| 4. Display | Band Opacity (%) | 25 | Opacity of the band (range 0 to 100). |
| 4. Display | Swept Zone Opacity (%) | 30 | Opacity of swept zones, when When Swept is Fade (range 5 to 100). |
| 4. Display | Show Price Labels | Off (false) | Shows the swing price on each untouched zone. |
| 4. Display | Show Legend | On (true) | Shows the color scale from weak to strong on the right edge of the chart. |

## 5. How to read it

A zone is a magnet, not a wall. Price is often pulled toward it. Price does not always stop there.

- **Sweep and return.** A wick goes through the zone, but the candle closes back on the original side. This is often a trap. A reversal can follow.
- **Break and hold.** Candles close beyond the zone and stay there. The move is likely to continue.
- **A swept zone has no fuel left.** The stop orders were already triggered. Do not expect a second reaction from the same zone.

Stronger zones (red, thick) matter more than weak zones (blue, thin).

## 6. Recommended setups

These are starting points. Test them in Playback or demo first.

| Chart | Swing Strength (bars) | Min Strength (%) | Use |
|---|---|---|---|
| 30-minute | 3 | about 60 | Big map of the main zones. |
| 5-minute | 2 | about 50 | Zones for the day. |
| 1-minute | - | - | Many users do not load the indicator here. They copy only the strongest 5-minute zones as global horizontal lines. |

## 7. Optional colors (to avoid confusion with a volume profile)

A volume profile can use similar colors. To tell them apart, change these settings in group **4. Display**:

- Weak Color: gray.
- Medium Color: orange.
- Strong Color: magenta.

## 8. Troubleshooting

**Too many zones on the chart**

- Raise **Min Strength (%)**.
- Raise **Swing Strength (bars)**.
- Lower **Max Zones**.
- Lower **Max Zone Age (bars)**.

**Zones disappear**

- **When Swept** is set to Remove (the default). A zone is deleted when price trades through it. Use Fade to keep a faded trace. Use Keep to leave it unchanged.
- **Max Zone Age (bars)** removes old zones. Set it to 0 to disable.
- **Max Zones** drops the oldest zones when the limit is reached.

**No zones appear**

- Min Strength (%) may be too high.
- Wait for the confirming bars to close.

## 9. Limitations

- The indicator shows where stops are likely to be. It cannot see real orders.
- Strength is a ranking against recent bars. It is not a prediction.
- Zones are confirmed late, by design. With a higher Swing Strength, they appear later.
- It works on closed bars only. Nothing is drawn for a bar that is still forming.
- It draws on the price panel only. It has no plots and no alerts.
- Results depend on the instrument, the timeframe, and the settings.

Educational tool. Not financial advice.
