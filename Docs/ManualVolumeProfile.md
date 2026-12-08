# Manual Volume Profile - User Manual

## 1. What it is

Manual Volume Profile is a drawing tool for NinjaTrader 8.

You choose a time range with two clicks. The tool then shows:

- The volume traded at each price (a horizontal histogram).
- The POC (Point of Control).
- The Value Area, with its VAH and VAL lines.
- The buy/sell delta.

## 2. Requirements and installation

**Installation**

1. Put `ManualVolumeProfile.cs` in the folder `Documents\NinjaTrader 8\bin\Custom\DrawingTools`.
2. In NinjaTrader, open the NinjaScript Editor.
3. Press F5 to compile.
4. Open a chart. Find "Manual Volume Profile" in the Drawing Tools menu.

**Data**

- The tool uses tick data from your data provider.
- You do not need Tick Replay.
- The tool loads the ticks once for each range.

**Use Tick Data and Max Tick Data Days**

- "Use Tick Data" is on by default. The profile is built from 1-tick historical data. This is accurate.
- If you turn it off, the tool uses the chart bars. It spreads each bar's volume evenly from its low to its high. This is approximate.
- "Max Tick Data Days" is the longest range that loads tick data. The default is 5 days.
- A longer range uses the bar approximation. This keeps loading time and memory low.
- When the bar approximation is used, the header shows "(approx.)".

## 3. Drawing it

1. Select "Manual Volume Profile" from the Drawing Tools menu.
2. Click once at the start time of the range.
3. Click once at the end time of the range.
4. The profile appears.

To change it later:

- Drag the start anchor or the end anchor to change the range.
- Drag the body (the inside of the box) to move the whole profile.

While you place or drag an anchor, the tool shows the fast bar approximation. When you stop, it loads the tick data.

## 4. What you see

- **Histogram rows.** Each row is one price level (or a few). A longer row means more volume at that price.
- **POC line.** A line at the price with the most volume.
- **VAH and VAL lines.** Two dashed lines at the top and bottom of the Value Area.
- **Header above the box.** It is always shown. It has "Vol ..." (total volume). In SplitBars and DeltaColumn modes it also has "Delta ... (x% buy)". If the data is approximate, "(approx.)" is added after the volume.
- **Price labels.** POC, VAH and VAL labels with prices. The "Show Labels" setting controls them. The VAH and VAL labels also need "Show Value Area Lines" on.
- **Range Box.** A dotted outline around the range.
- **Delta column (DeltaColumn mode).** A column on the right side of the range. Green bars go right (buyers stronger). Red bars go left (sellers stronger).
- **Split bars (SplitBars mode).** Each row is split in two. Sell volume is on the left. Buy volume is on the right.

**Definitions**

- **POC (Point of Control):** the price level with the most traded volume.
- **Value Area:** the band of prices around the POC that holds a set share of the volume (70% by default).
- **VAH (Value Area High):** the top price of the Value Area.
- **VAL (Value Area Low):** the bottom price of the Value Area.
- **Delta:** buy volume minus sell volume. Buy volume is trades at the ask. Sell volume is trades at the bid.

## 5. The BOX button

- When the profile is selected, a small "BOX" button appears inside its top-right corner.
- Click it to hide or show the placeholder. The placeholder is the Range Box outline and the center line of the delta column.
- This is the same as the "Show Placeholder" setting.
- The text of the button is white when the placeholder is shown. It is gray when the placeholder is hidden.
- The button does not appear when the box is very small.

## 6. Settings

Open the settings by double-clicking the profile, or by right-clicking it and choosing Properties.

| Group | Setting | Default | What it does |
|---|---|---|---|
| 1. Profile | Use Tick Data | On | Builds the profile from 1-tick historical data (accurate). When off, each bar's volume is spread evenly across its high-low range (approximate). |
| 1. Profile | Max Tick Data Days | 5 | Ranges longer than this use the bar approximation instead of tick data. Allowed values: 1 to 365. |
| 1. Profile | Ticks Per Row | 1 | Minimum number of price ticks grouped into each histogram row. Minimum value: 1. |
| 1. Profile | Max Rows | 150 | Upper limit of rows. If the range needs more rows than this, the rows become wider automatically. Allowed values: 10 to 2000. |
| 1. Profile | Value Area (%) | 70 | Share of the total volume that the Value Area must contain. It grows outward from the POC. Allowed values: 1 to 100. |
| 1. Profile | Histogram Width (%) | 60 | Width of the longest row, as a percentage of the width of the selected range. Allowed values: 5 to 100. |
| 1. Profile | Delta Display | SplitBars | Options: **SplitBars** (each row shows sell volume on the left and buy volume on the right), **DeltaColumn** (a net delta column on the right of the range; green = buyers stronger, red = sellers stronger), **Off** (volume only; the Value Area rows are highlighted). |
| 2. Display | Show Value Area Lines | On | Shows the VAH and VAL lines. |
| 2. Display | Extend POC Right | Off | Extends the POC line to the right edge of the chart. |
| 2. Display | Extend Value Area Right | Off | Extends the VAH and VAL lines to the right edge of the chart. |
| 2. Display | Show Labels | On | Shows the POC, VAH and VAL tags with their prices. The volume and delta header is always shown. |
| 2. Display | Show Range Box | On | Shows the dotted outline of the range. It also needs "Show Placeholder" on (see below). |
| 2. Display | Show Placeholder | On | Range Box outline and the delta column center line. You can also toggle it with the BOX button. |
| 3. Colors | Profile | Gray, mostly transparent | Color of the histogram rows outside the Value Area (modes Off and DeltaColumn). |
| 3. Colors | Value Area | Steel blue, partly transparent | Color of the histogram rows inside the Value Area (modes Off and DeltaColumn). |
| 3. Colors | Buy Volume | Green, partly transparent | Buy part of each row. SplitBars histogram only. |
| 3. Colors | Sell Volume | Red, partly transparent | Sell part of each row. SplitBars histogram only. |
| 3. Colors | Delta Column Buy | Green, partly transparent | DeltaColumn bars where buyers were stronger. |
| 3. Colors | Delta Column Sell | Red, partly transparent | DeltaColumn bars where sellers were stronger. |
| 3. Colors | Delta Label Buy | Green | Color of the delta number in the header when buyers were stronger. |
| 3. Colors | Delta Label Sell | Red | Color of the delta number in the header when sellers were stronger. |
| 3. Colors | POC Line | Gold, solid, width 2 | Line style and color of the POC line. Also used for the POC label. |
| 3. Colors | Value Area Lines | Steel blue, dashed, width 1 | Line style and color of the VAH and VAL lines. Also used for their labels. |
| 3. Colors | Range Box | Dark gray, dotted, width 1 | Line style and color of the range box and the delta column center line. |

**Which color paints what**

- Buy Volume and Sell Volume: the SplitBars histogram only.
- Delta Column Buy and Delta Column Sell: the bars of the DeltaColumn.
- Delta Label Buy and Delta Label Sell: the delta number in the header.
- The "Vol ..." text uses the text color of the chart theme.
- Profile and Value Area colors: the histogram in modes Off and DeltaColumn. In SplitBars mode they are not used.

## 7. How to read it

- Price inside the Value Area means balance. Buyers and sellers agree on the price.
- Price leaves the Value Area and stays outside means acceptance. The market accepts the new prices.
- Price leaves the Value Area and comes back inside means rejection. Price often moves back toward the POC.
- Delta shows who pushed the price at each level. It does not show who won.
- A high-volume row is a price the market valued. A low-volume row is a price the market passed through fast.

## 8. Typical use

Draw the profile over yesterday's session. Use these settings:

1. Set "Delta Display" to DeltaColumn.
2. Turn on "Extend POC Right".
3. Turn on "Extend Value Area Right".
4. Keep "Show Value Area Lines" and "Show Labels" on.

The POC, VAH and VAL of yesterday then continue into today as reference levels. This works on 5-minute and 1-minute charts. Draw it again on each chart, or copy the settings.

## 9. Troubleshooting

| Message or problem | Meaning and what to do |
|---|---|
| "loading tick data..." | The tool is loading ticks. Wait a few seconds. The chart repaints by itself. |
| "tick data unavailable, using bar approximation" | The data provider did not return ticks for this range, or the request failed. The tool uses bars and shows "(approx.)". Check your data connection and tick history. |
| "range over N days, using bar approximation" | The range is longer than "Max Tick Data Days". Make the range shorter, or raise the setting. |
| "No volume in range" | There are no bars with volume between the two anchors. Move the anchors. |
| Nothing visible in SplitBars mode | The Buy Volume and Sell Volume colors may be transparent. Set a visible color. The POC line, header and labels should still show. |
| Header shows "(approx.)" | The profile uses the bar approximation. Volume per price and delta are estimates. |
| Newest bars look less exact | Bars that form after the tick data loaded are approximated from where each bar closed inside its range. The last bar of the range is also approximated while it is still forming. To load exact data, re-anchor the range: drag an anchor slightly. The tool then reloads the ticks. |

## 10. Limitations

- Without tick data, the profile is an estimate. The tool spreads each bar's volume evenly from low to high.
- Buy and sell volume come from trades at the ask or the bid. If the data has no usable bid/ask, the tool uses the tick rule (an uptick is a buy, a downtick is a sell).
- Long ranges (over "Max Tick Data Days") are always approximate.
- The tool does not look inside the bar for the real order of trades when it uses the approximation.
- The profile depends on the data of your provider. Different providers can give slightly different numbers.
- The tool does not give signals or advice.

Educational tool. Not financial advice.
