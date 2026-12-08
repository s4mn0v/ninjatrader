# NinjaTrader 8 Order Flow Toolkit

A set of custom indicators, drawing tools and ATM templates for scalping micro Nasdaq futures (MNQ) with order flow.
None of them needs Tick Replay.

## Contents

| Component | Type | File | Manual |
|---|---|---|---|
| Cumulative Volume Delta | Indicator | Indicators\CumulativeVolumeDelta.cs | [CumulativeVolumeDelta.md](CumulativeVolumeDelta.md) |
| Deep Chart Bubbles | Indicator | Indicators\DeepChartBubbles.cs | [DeepChartBubbles.md](DeepChartBubbles.md) |
| Liquidity Zones | Indicator | Indicators\LiquidityZones.cs | [LiquidityZones.md](LiquidityZones.md) |
| Manual Volume Profile | Drawing tool | DrawingTools\ManualVolumeProfile.cs | [ManualVolumeProfile.md](ManualVolumeProfile.md) |
| Risk Reward Free | Drawing tool | DrawingTools\FreeRiskReward.cs | [FreeRiskReward.md](FreeRiskReward.md) |
| ATM strategies 100-2000, 400-2000, 650-1000, 700-2000, 1000-2000, 1500-2000, 2000-2000 | ATM templates | Documents\NinjaTrader 8\templates\AtmStrategy\*.xml | [ATM-Strategies.md](ATM-Strategies.md) |

Paths are relative to `Documents\NinjaTrader 8\bin\Custom`, except the ATM templates.

## Installation

1. Copy the indicator `.cs` files to `Documents\NinjaTrader 8\bin\Custom\Indicators`.
2. Copy the drawing tool `.cs` files to `Documents\NinjaTrader 8\bin\Custom\DrawingTools`.
3. In NinjaTrader, open **New > NinjaScript Editor**.
4. Press **F5** to compile. Fix any error shown before you continue.
5. Copy the ATM `.xml` files to `Documents\NinjaTrader 8\templates\AtmStrategy`.

Where each item appears:

- Indicators: right-click a chart, choose **Indicators**, then look in the Available list.
- Drawing tools: right-click a chart, choose **Drawing Tools**, or use the toolbar drawing menu.
- ATM templates: in the Chart Trader panel, open the **ATM Strategy** drop-down list.

Maintenance note: keep the `.cs` files with Windows line endings (CRLF). With LF-only line endings, NinjaTrader can duplicate the generated-code region of indicators and the compile fails.

## Components

### Cumulative Volume Delta

Shows the running total of aggressive buys minus aggressive sells in a separate panel. It resets at a time you choose. It marks divergences between price and delta. Use it at a key level to see who is in control.

[CAPTURA DEL INDICADOR CUMULATIVE VOLUME DELTA]

Manual: [CumulativeVolumeDelta.md](CumulativeVolumeDelta.md)

### Deep Chart Bubbles

Draws one bubble for each large aggressive trade. The bubble size shows the number of contracts. Use it to see where big orders hit the market.

<img width="1000" height="637" alt="image" src="https://github.com/user-attachments/assets/862071ba-773b-45e7-ae3b-348ac5073a7e" />

Manual: [DeepChartBubbles.md](DeepChartBubbles.md)

### Liquidity Zones

Marks swing highs and lows, where stop orders usually rest. Zones are colored weak, medium or strong. A zone is removed or faded when price sweeps it. Use it to choose levels to watch.

[CAPTURA DEL INDICADOR LIQUIDITY ZONES]

Manual: [LiquidityZones.md](LiquidityZones.md)

### Manual Volume Profile

Shows volume by price between two clicks. It marks POC, VAH and VAL. You can show a delta column or split bars. The BOX button hides the empty frame. Use it on yesterday's session or on any range you pick.

<img width="468" height="495" alt="image" src="https://github.com/user-attachments/assets/bac623b0-f889-4b57-8561-e5ebbb90d8ab" />

Manual: [ManualVolumeProfile.md](ManualVolumeProfile.md)

### Risk Reward Free

A drawing of entry, stop and target. It sizes the contracts from a maximum dollar loss, with a Max Contracts cap. It shows the dollar total to each side. Its buy and sell buttons send orders with the ATM selected in Chart Trader. Use it to size and place each trade.

[CAPTURA DEL RISK REWARD FREE]

Manual: [FreeRiskReward.md](FreeRiskReward.md)

### ATM templates

Single-target brackets named `<target>-<stop>` in dollars. For example, `400-2000` has a 400 dollar target and a 2000 dollar stop. Choose one in Chart Trader before you send an order.

[CAPTURA DEL MENU ATM EN CHART TRADER]

Manual: [ATM-Strategies.md](ATM-Strategies.md)

## Recommended layout

Use three charts of the same instrument.

**30-minute map.** Liquidity Zones and a volume profile. Use it only before the open.

[CAPTURA DEL GRAFICO DE 30 MINUTOS]

**5-minute context.** Yesterday's profile with the delta column, Liquidity Zones, and CVD without wicks.

[CAPTURA DEL GRAFICO DE 5 MINUTOS]

**1-minute execution.** Profile lines, Deep Chart Bubbles, CVD with wicks, the strongest 5-minute zones copied as global horizontal lines, and Risk Reward Free.

[CAPTURA DEL GRAFICO DE 1 MINUTO]

Full screen with the three charts:

[CAPTURA DEL ESCRITORIO COMPLETO]

## Daily routine

1. Check the economic calendar.
2. Mark your levels before the New York open.
3. Wait for price to reach a level.
4. Read the bubbles and CVD at that level.
5. Size and send the trade with Risk Reward Free and an ATM template.
6. Log the result.

## Disclaimer

Educational tools. Not financial advice. Futures trading involves substantial risk.
