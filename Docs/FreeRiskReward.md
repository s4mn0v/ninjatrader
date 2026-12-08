# Risk Reward Free

## 1. What it is

Risk Reward Free is a drawing tool for NinjaTrader 8.
You draw an entry and a stop. The tool places the target for you.
It also calculates how many contracts you can use without losing more than a dollar amount you choose.
It has two buttons on the chart (COMPRAR and VENDER) that send the order through Chart Trader.

## 2. Requirements and installation

Requirements:

- NinjaTrader 8.
- Chart Trader open on the chart (needed only for the quantity box and the buttons).

Installation:

1. Copy `FreeRiskReward.cs` into `Documents\NinjaTrader 8\bin\Custom\DrawingTools\`.
2. In NinjaTrader, open New > NinjaScript Editor.
3. Press F5 to compile. Wait until there are no errors.
4. On a chart, open the Drawing Tools menu and select "Risk Reward Free".

## 3. Drawing it

1. Select "Risk Reward Free" in the Drawing Tools menu.
2. Click 1 on the chart: this sets the entry price.
3. Move the mouse and click 2: this sets the stop price.
4. The target appears by itself. Its distance is the entry-to-stop distance multiplied by Ratio (1:x). With Ratio 3, the target is 3 times as far from the entry as the stop.

Changing the drawing after it is finished:

- Drag the stop: the target is recalculated with the same Ratio.
- Drag the target: the stop is recalculated with the same Ratio.
- Drag the entry: the entry moves and the target is recalculated from the current stop.
- Click on a line of the drawing and drag: the whole drawing moves.
- Prices are rounded to the tick size of the instrument.
- If the drawing is locked, it cannot be moved or edited.

## 4. What you see on the chart

- **Entry line.** A line at the entry price (default color Goldenrod). It has no text label.
- **Stop line.** A line at the stop price (default color Crimson).
- **Target line.** A line at the target price (default color SeaGreen).
- **Anchor line.** A thin line that joins entry with stop, and entry with target (default DarkGray).
- **Shaded zones.** One zone between entry and stop, and one between entry and target. They use the "Fondo del Stop" and "Fondo del Target" settings.
- **Partial RR lines (optional).** Shown when "Mostrar RRs intermedios (1:x)" is on and Ratio is greater than 1. There is one line for each whole number from 1 up to Ratio (maximum 50). The line that is the target itself is not repeated. Each line has a label such as `RR 1:2 TP: $80`. The dollar value is for ONE contract.
- **Two dollar labels.** Each label shows the total money from the entry to one line, with the format `$360`.
  - Total = contracts x value per contract.
  - One label is shown above the top line (the line that is higher on the chart).
  - The other label is shown below the bottom line.
  - For a long trade the top label is the target and the bottom label is the stop. For a short trade it is the opposite.
- **COMPRAR and VENDER buttons.** COMPRAR (buy, green) and VENDER (sell, red). They are at the bottom center of the chart panel. They appear only when the drawing is complete (entry, stop and target).

Notes:

- All text labels (partial RR labels and the two dollar labels) are hidden when "Posicion del texto" is Off.
- The code has a function that builds a stop text (`C:... ML:... SL:...`) using "Unidad a mostrar". The current drawing code does not call it. In this version, "Unidad a mostrar" has no visible effect on the chart.

## 5. Settings table

Open the settings by double-clicking the drawing, or right-click > Properties.
Names are shown exactly as in NinjaTrader. Some are in Spanish.

| Group | Setting (as shown) | Default | What it does |
|---|---|---|---|
| (Anchors) | Entry | Set by click 1 | Price and time of the entry point. |
| (Anchors) | Stop | Set by click 2 | Price and time of the stop point. |
| General | Ratio (1:x) | 3 | Reward-to-risk ratio. Target distance = stop distance x Ratio. Cannot be negative. |
| General | Stop Loss maximo (USD) | 500 | Maximum loss in US dollars that you accept. Used to calculate the number of contracts (see section 6). |
| General | Max Contracts | 20 | Upper limit for the contracts set in Chart Trader and sent by the buttons. 0 = no limit. |
| General | Unidad a mostrar | Currency | Unit used to write the stop distance (Currency, Percent, Ticks, Pips, or price). In this version the stop text is not drawn, so you will not see a change. |
| General | Posicion del texto | ExtremeLeft | Where the labels are placed (for example InsideLeft, InsideRight, ExtremeLeft, ExtremeRight). Off hides all labels. |
| General | Mostrar RRs intermedios (1:x) | On | Draws the partial lines 1:1, 1:2, and so on, with their "RR 1:x TP: $" labels. Only when Ratio is greater than 1. |
| General | Ajustar contratos en Chart Trader | On | Writes the calculated quantity into the Chart Trader quantity box. |
| Lineas | Extender lineas a la izquierda | Off | Extends the lines and zones to the left edge of the panel. |
| Lineas | Extender lineas a la derecha | Off | Extends the lines and zones to the right edge of the panel. |
| Lineas | Linea ancla | DarkGray, solid, width 1, opacity 50 | Style of the thin line that joins entry, stop and target. |
| Lineas | Linea Stop | Crimson, solid, width 2 | Style of the stop line. |
| Lineas | Linea Target | SeaGreen, solid, width 2 | Style of the target line and the partial lines. Also the color of the partial labels. |
| Lineas | Linea Entry | Goldenrod, solid, width 2 | Style of the entry line. |
| Lineas | Fondo del Stop | Crimson, opacity 20 | Color of the shaded zone between entry and stop. |
| Lineas | Fondo del Target | SeaGreen, opacity 20 | Color of the shaded zone between entry and target. |

## 6. How the contract quantity is calculated

Step by step:

1. Risk per contract = distance from entry to stop (in price points) x point value of the instrument.
2. Contracts = Stop Loss maximo (USD) / risk per contract.
3. The result is rounded DOWN to a whole number (floor).
4. If Max Contracts is greater than 0, the result cannot be higher than Max Contracts. 0 means no limit.
5. The result cannot be higher than an internal maximum of 100 contracts.
6. The result is never lower than 1.

Consequence of the minimum of 1: if the stop is very wide, the calculation can give less than 1 contract. The tool still uses 1 contract. In that case the real loss can be LARGER than "Stop Loss maximo (USD)". Check the dollar label below the stop before you send an order.

"Ajustar contratos en Chart Trader": when it is On, the tool writes this quantity into the Chart Trader quantity box. It does this after you finish drawing, and after you drag an anchor or the drawing. If you change Ratio or Stop Loss maximo in the settings window, move the stop a little to refresh the quantity.

## 7. Sending an order with the buttons

Click COMPRAR to buy or VENDER to sell. The order is sent at once. There is no confirmation window.

What the tool uses:

- The account selected in Chart Trader.
- The ATM strategy selected in Chart Trader. If it is "None", a plain order is sent without stop and target. To create ATM templates, see [ATM-Strategies.md](ATM-Strategies.md).
- The quantity from section 6.
- The entry price of the drawing, as the order price. Time in force is Day.

Order type (compares the entry with the current price):

| Button | Entry compared with current price | Order type |
|---|---|---|
| COMPRAR | Entry below the current price | Limit |
| COMPRAR | Entry at or above the current price | Stop Market |
| VENDER | Entry above the current price | Limit |
| VENDER | Entry at or below the current price | Stop Market |

If the tool cannot read the current price, it sends a Limit order.
Chart Trader must be open. The tool writes messages in the NinjaScript Output window.

## 8. Step-by-step example

Instrument: MNQ. Tick size 0.25. Point value $2. Settings: Stop Loss maximo (USD) = 150, Max Contracts = 20, Ratio = 3.

1. Click 1 at 20000.00 (entry).
2. Click 2 at 19980.00 (stop). The stop is 20 points away.
3. Risk per contract = 20 x $2 = $40.
4. Contracts = 150 / 40 = 3.75, rounded down to 3. This is below Max Contracts, so 3 is used.
5. The target is placed at 20000 + 20 x 3 = 20060.00.
6. Labels: `$360` above the target line (3 x $120) and `$120` below the stop line (3 x $40).
7. Partial lines: `RR 1:1 TP: $40` at 20020 and `RR 1:2 TP: $80` at 20040. The 1:3 level is the target.
8. Chart Trader quantity changes to 3.
9. The current price is 20010. Click COMPRAR. The entry (20000) is below the price, so a Limit buy order for 3 contracts is sent at 20000.

Cap example: with a stop of 2 points, risk per contract = $4. 150 / 4 = 37. Max Contracts limits it to 20. The loss at the stop is then 20 x $4 = $80, below $150.

## 9. Troubleshooting

- **Nothing happens when I click a button.** Chart Trader is closed. Open it from the chart toolbar. Check the NinjaScript Output window for the message.
- **The message says no account is selected.** Select an account in the Chart Trader account box.
- **The order has no stop or target.** The ATM strategy in Chart Trader is "None". Select an ATM template.
- **The quantity looks wrong.**
  - Check "Stop Loss maximo (USD)" and "Max Contracts".
  - The minimum is 1 contract, even if the stop is very wide.
  - The maximum is 100.
  - If "Ajustar contratos en Chart Trader" is Off, the Chart Trader box is not changed. The buttons still use the calculated quantity.
  - After changing settings, move the stop a little to refresh the Chart Trader box.
- **The labels are gone.** "Posicion del texto" is Off. Select another position.
- **The buttons are not visible.** The drawing is not complete. Finish click 2.
- **The drawing does not compile or does not appear in the menu.** Press F5 in the NinjaScript Editor and read the error list.

## 10. Limitations

- Orders are sent immediately, without a confirmation window.
- The tool does not manage the trade after the order is sent. The ATM strategy does that.
- The tool uses the instrument point value. Check that it is correct for your instrument.
- For Forex, the contract calculation uses the same formula. Check the result before trading.
- The quantity is limited to 100 contracts.
- The buttons are drawn at the bottom center of the panel and cannot be moved.
- "Unidad a mostrar" has no visible effect in this version.
- Alerts can be set on the entry, stop and target lines.

Educational tool. Not financial advice.
