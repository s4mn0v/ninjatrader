# ATM Strategy Templates

A simple manual for the 7 ATM strategy templates.

## 1. What an ATM strategy is

ATM means Advanced Trade Management. An ATM strategy is a saved set of order rules.

When your entry order fills, NinjaTrader attaches a stop loss and a profit target automatically. You do not place them by hand.

## 2. Where the files live and how to install them

The files are XML files. They are stored in this folder:

`Documents\NinjaTrader 8\templates\AtmStrategy`

To install them:

1. Copy the XML files into that folder.
2. Restart NinjaTrader, or close and reopen Chart Trader.
3. Open Chart Trader on a chart.
4. In the **ATM Strategy** dropdown, pick the template you want.

## 3. The 7 templates

The name of each template is `<profit target>-<stop loss>`. Both values are in US dollars.

| Template | Profit target ($) | Stop loss ($) | Quantity | Reward:risk ratio (target/stop) | Win rate needed to break even before costs (stop/(stop+target)) |
|----------|-------------------|---------------|----------|---------------------------------|------------------------------------------------------------------|
| 100-2000 | 100 | 2000 | 13 | 0.05 | 95.2% |
| 400-2000 | 400 | 2000 | 25 | 0.20 | 83.3% |
| 650-1000 | 650 | 1000 | 7 | 0.65 | 60.6% |
| 700-2000 | 700 | 2000 | 55 | 0.35 | 74.1% |
| 1000-2000 | 1000 | 2000 | 55 | 0.50 | 66.7% |
| 1500-2000 | 1500 | 2000 | 25 | 0.75 | 57.1% |
| 2000-2000 | 2000 | 2000 | 16 | 1.00 | 50.0% |

"Before costs" means commissions and slippage are not included. With costs, the needed win rate is higher.

Settings that are the same in all 7 templates:

- Calculation mode: Currency.
- One bracket. All contracts exit at one target.
- The stop is a stop market order (stop limit is not used).
- Time in force: GTC.
- No reverse at stop or target.
- No chase.
- No market-if-touched (MIT) for the profit target.
- Set order quantity: Strategy.
- Stop and target handling: Per entry execution.
- Connection loss handling: Keep running.

No auto breakeven, auto trail or simulated stop elements were found in the XML files. The absence of these elements in the file does not prove they are off. Check them in the ATM window before you use a template.

## 4. How Currency mode works

In Currency mode you enter dollar amounts. NinjaTrader converts each amount into a price distance. It uses the point value of the instrument and the quantity.

Point values:

- MNQ: $2 per point for each micro contract.
- NQ: $20 per point for each contract.

This manual does not state whether the dollar amount applies per contract or to the whole position. Do not assume it. Before you trade live, use a simulation account. Place an order and look at where the stop and the target appear on the chart for your instrument. Compare the distance with the dollar amount.

## 5. Use with the Risk Reward Free drawing tool

The COMPRAR and VENDER buttons of the Risk Reward Free tool send the entry order. They use the ATM strategy that is selected in Chart Trader. See [FreeRiskReward.md](FreeRiskReward.md).

These templates use Set order quantity = Strategy. So the quantity can come from the template instead of from the tool. Check the real order quantity in a simulation account first.

## 6. Risk notes for prop accounts

These are facts. They are not advice.

- A $2,000 stop equals the whole maximum loss of a 50K evaluation that has a $2,000 drawdown.
- Slippage or commissions can make the real loss larger than $2,000.
- A quantity of 55 is more than a limit of 40 micro contracts (4 mini contracts).
- A quantity of 25 is more than a limit of 20 micro contracts. Some funded accounts use this limit.
- Check the rules of your firm before you use any template.

## 7. How to edit a template safely

1. Open Chart Trader.
2. In the **ATM Strategy** dropdown, choose **Custom** (or the edit option).
3. Change the values you need, such as target, stop or quantity.
4. Save the result under a new name. Do not overwrite the original.
5. Test the new template on a simulation account.

Educational document. Not financial advice.
