//
// Risk Reward Free - herramienta de dibujo para NinjaTrader 8
//
// Libre para usar, modificar y compartir gratis.
// Sin licencia, sin bloqueos, sin conexion a internet, sin restricciones de cuenta.
//
// Que hace:
//   - Dibuja Entry / Stop / Target (RR configurable, por defecto 1:3).
//   - Calcula los contratos para no pasar de una perdida maxima en USD (StopLoss).
//   - Muestra lineas parciales 1:1, 1:2, 1:3... con su valor en USD por contrato.
//   - Opcional: ajusta la cantidad del Chart Trader con los contratos calculados.
//
// Instalacion:
//   1) Copia este archivo en  Documentos\NinjaTrader 8\bin\Custom\DrawingTools\
//   2) En NinjaTrader: New > NinjaScript Editor > F5 (compilar).
//   3) En el grafico: Drawing Tools > "Risk Reward Free".
//
// Aviso: operar futuros y CFDs tiene riesgo. Usalo bajo tu propia responsabilidad.
//
#region Using declarations

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NinjaTrader.Cbi;
using NinjaTrader.Core.FloatingPoint;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Chart;
using NinjaTrader.Gui.Tools;

#endregion

namespace NinjaTrader.NinjaScript.DrawingTools
{
	public class FreeRiskReward : DrawingTool
	{
		private const int		cursorSensitivity	= 15;
		private const int		maxChartTraderQty	= 100;

		// Botones Buy/Sell (abajo al centro del panel, en pixeles de pantalla)
		private const float	buttonWidth			= 72f;
		private const float	buttonHeight		= 28f;
		private const float	buttonMargin		= 10f;
		private const float	buttonGap			= 8f;

		private ChartAnchor		editingAnchor;
		private bool			needsRatioUpdate	= true;
		private bool			quantityDirty;
		private double			ratio				= 3;

		#region Propiedades

		private bool DrawTarget
		{
			get { return (RiskAnchor != null && !RiskAnchor.IsEditing) || (RewardAnchor != null && !RewardAnchor.IsEditing); }
		}

		[Display(Order = 1)]
		public ChartAnchor EntryAnchor { get; set; }

		[Display(Order = 2)]
		public ChartAnchor RiskAnchor { get; set; }

		[Browsable(false)]
		public ChartAnchor RewardAnchor { get; set; }

		public override IEnumerable<ChartAnchor> Anchors
		{
			get { return new[] { EntryAnchor, RiskAnchor, RewardAnchor }; }
		}

		public override object Icon { get { return Icons.DrawRiskReward; } }

		public override bool SupportsAlerts { get { return true; } }

		[Range(0, double.MaxValue)]
		[Display(Name = "Ratio (1:x)", GroupName = "General", Order = 1)]
		public double Ratio
		{
			get { return ratio; }
			set
			{
				if (ratio.ApproxCompare(value) == 0)
					return;
				ratio = value;
				needsRatioUpdate = true;
			}
		}

		[Display(Name = "Stop Loss maximo (USD)", GroupName = "General", Order = 2)]
		public double StopLoss { get; set; }

		[Range(0, int.MaxValue)]
		[Display(Name = "Max Contracts", Description = "Upper limit for the contracts set in Chart Trader and sent by the buttons. 0 = no limit.", GroupName = "General", Order = 3)]
		public int MaxContracts { get; set; }

		[Display(Name = "Unidad a mostrar", GroupName = "General", Order = 4)]
		public ValueUnit DisplayUnit { get; set; }

		[Display(Name = "Posicion del texto", GroupName = "General", Order = 5)]
		public TextLocation TextAlignment { get; set; }

		[Display(Name = "Mostrar RRs intermedios (1:x)", GroupName = "General", Order = 6)]
		public bool ShowPartials { get; set; }

		[Display(Name = "Ajustar contratos en Chart Trader", GroupName = "General", Order = 7)]
		public bool AdjustChartTraderQty { get; set; }

		[Display(Name = "Extender lineas a la izquierda", GroupName = "Lineas", Order = 1)]
		public bool IsExtendedLinesLeft { get; set; }

		[Display(Name = "Extender lineas a la derecha", GroupName = "Lineas", Order = 2)]
		public bool IsExtendedLinesRight { get; set; }

		[Display(Name = "Linea ancla", GroupName = "Lineas", Order = 3)]
		public Stroke AnchorLineStroke { get; set; }

		[Display(Name = "Linea Stop", GroupName = "Lineas", Order = 4)]
		public Stroke StopLineStroke { get; set; }

		[Display(Name = "Linea Target", GroupName = "Lineas", Order = 5)]
		public Stroke TargetLineStroke { get; set; }

		[Display(Name = "Linea Entry", GroupName = "Lineas", Order = 6)]
		public Stroke EntryLineStroke { get; set; }

		[Display(Name = "Fondo del Stop", GroupName = "Lineas", Order = 7)]
		public Stroke StopLineStrokeBack { get; set; }

		[Display(Name = "Fondo del Target", GroupName = "Lineas", Order = 8)]
		public Stroke TargetLineStrokeBack { get; set; }

		#endregion

		#region Helpers de calculo

		private MasterInstrument Master
		{
			get
			{
				return (AttachedTo != null && AttachedTo.Instrument != null) ? AttachedTo.Instrument.MasterInstrument : null;
			}
		}

		private double Round(double price)
		{
			MasterInstrument m = Master;
			return m == null ? price : m.RoundToTickSize(price);
		}

		// Riesgo en USD de UN contrato (distancia entry-stop)
		private double RiskPerContract()
		{
			MasterInstrument m = Master;
			if (m == null)
				return 0;
			return Math.Abs(Round(EntryAnchor.Price) - Round(RiskAnchor.Price)) * m.PointValue;
		}

		// total dollars (qty x per-contract value) from entry to linePrice
		private string MoneyText(double linePrice)
		{
			int qty				= GetOrderQuantity();
			double perContract	= Math.Abs(Round(linePrice) - Round(EntryAnchor.Price)) * Master.PointValue;
			return "$" + (qty * perContract).ToString("#,0.##");
		}

		// Contratos para no superar la perdida maxima (StopLoss)
		private double GetContracts()
		{
			double riskPerContract = RiskPerContract();
			return riskPerContract > 0 ? Math.Round(StopLoss / riskPerContract, 2) : 0;
		}

		// True when the risk-based count is cut down by MaxContracts
		private bool IsContractCapActive()
		{
			return MaxContracts > 0 && Math.Floor(GetContracts()) > MaxContracts;
		}

		private string FormatDistance(double price)
		{
			MasterInstrument m = Master;
			double entry	= Round(EntryAnchor.Price);
			double dist		= Math.Abs(Round(price) - entry);
			double tick		= m.TickSize;

			switch (DisplayUnit)
			{
				case ValueUnit.Currency:
					double lot = m.InstrumentType == InstrumentType.Forex ? Account.All[0].ForexLotSize : 1;
					return Core.Globals.FormatCurrency(dist / tick * (tick * m.PointValue * lot));
				case ValueUnit.Percent:
					return entry != 0 ? (dist / entry).ToString("P", Core.Globals.GeneralOptions.CurrentCulture) : "";
				case ValueUnit.Ticks:
					return (dist / tick).ToString("F0") + " " + ValueUnit.Ticks;
				case ValueUnit.Pips:
					return (dist / tick / 10).ToString("F0") + " " + ValueUnit.Pips;
				default:
					return m.FormatPrice(Round(price));
			}
		}

		private string StopText()
		{
			// With the cap active the real risk is below StopLoss, so show the capped size and its loss
			if (IsContractCapActive())
				return string.Format("C:{0} MAX ML:${1} SL: {2}", MaxContracts, Math.Round(MaxContracts * RiskPerContract(), 2).ToString("0.##"), FormatDistance(RiskAnchor.Price));

			return string.Format("C:{0} ML:${1} SL: {2}", GetContracts().ToString("0.##"), StopLoss, FormatDistance(RiskAnchor.Price));
		}

		// USD por contrato al nivel 1:level
		private string TargetText(double level)
		{
			return string.Format("RR 1:{0} TP: ${1}", level.ToString("0.##"), Math.Round(RiskPerContract() * level, 2).ToString("0.##"));
		}

		#endregion

		#region Botones Buy / Sell

		// Los dos botones van centrados horizontalmente en el panel, pegados al borde inferior,
		// para no tapar lo que se dibuja en las esquinas (por ejemplo el temporizador de la vela).
		private float ButtonsLeftX(ChartPanel chartPanel)
		{
			float totalWidth = buttonWidth * 2 + buttonGap;
			return (float)chartPanel.X + ((float)chartPanel.W - totalWidth) / 2f;
		}

		private SharpDX.RectangleF GetBuyButtonRect(ChartPanel chartPanel)
		{
			float x = ButtonsLeftX(chartPanel);
			float y = (float)(chartPanel.Y + chartPanel.H) - buttonMargin - buttonHeight;
			return new SharpDX.RectangleF(x, y, buttonWidth, buttonHeight);
		}

		private SharpDX.RectangleF GetSellButtonRect(ChartPanel chartPanel)
		{
			float x = ButtonsLeftX(chartPanel) + buttonWidth + buttonGap;
			float y = (float)(chartPanel.Y + chartPanel.H) - buttonMargin - buttonHeight;
			return new SharpDX.RectangleF(x, y, buttonWidth, buttonHeight);
		}

		private static bool RectContains(SharpDX.RectangleF rect, Point p)
		{
			return p.X >= rect.X && p.X <= rect.X + rect.Width && p.Y >= rect.Y && p.Y <= rect.Y + rect.Height;
		}

		// Final quantity for the buttons and the Chart Trader: rounded down so the max loss is not
		// exceeded, capped by MaxContracts (when set) and maxChartTraderQty, minimum 1
		private int GetOrderQuantity()
		{
			int qty = (int)Math.Floor(GetContracts());
			if (MaxContracts > 0)
				qty = Math.Min(qty, MaxContracts);
			return Math.Max(1, Math.Min(qty, maxChartTraderQty));
		}

		// Precio de mercado actual, usado para decidir si la orden debe ser Limit o Stop.
		private double? GetCurrentMarketPrice()
		{
			if (AttachedTo == null || AttachedTo.Instrument == null)
				return null;

			var md = AttachedTo.Instrument.MarketData;
			if (md != null)
			{
				if (md.Last != null)
					return md.Last.Price;
				if (md.Bid != null && md.Ask != null)
					return (md.Bid.Price + md.Ask.Price) / 2.0;
			}

			return null;
		}

		// Envia una orden al precio del Entry, con la cantidad calculada, atada a la
		// plantilla ATM que este seleccionada en el Chart Trader (si hay una seleccionada;
		// si esta en "Ninguno" se envia como orden simple, igual que hace el Chart Trader).
		//
		// El tipo de orden (Limit o Stop) se decide comparando el Entry contra el precio
		// actual, para que SIEMPRE espere hasta llegar exactamente al Entry sin importar si
		// esta arriba o abajo del mercado (una Limit "a favor" del mercado se ejecutaria de
		// inmediato al precio actual en vez de esperar; una Stop en ese caso si espera).
		private void SendChartTraderOrder(ChartControl chartControl, bool isBuy)
		{
			if (chartControl == null || !DrawTarget || AttachedTo == null || AttachedTo.Instrument == null)
				return;

			Chart ownerChart = chartControl.OwnerChart;
			if (ownerChart == null || ownerChart.ChartTrader == null)
			{
				Print("FreeRiskReward: no se encontro el panel de Chart Trader (abrelo primero).");
				return;
			}

			Account account = ownerChart.ChartTrader.Account;
			if (account == null)
			{
				Print("FreeRiskReward: no hay cuenta seleccionada en el Chart Trader.");
				return;
			}

			int			qty			= GetOrderQuantity();
			double		entryPrice	= Round(EntryAnchor.Price);
			OrderAction	action		= isBuy ? OrderAction.Buy : OrderAction.SellShort;

			double?	marketPrice	= GetCurrentMarketPrice();
			OrderType orderType	= OrderType.Limit;

			if (marketPrice.HasValue)
			{
				if (isBuy)
					orderType = entryPrice < marketPrice.Value ? OrderType.Limit : OrderType.StopMarket;
				else
					orderType = entryPrice > marketPrice.Value ? OrderType.Limit : OrderType.StopMarket;
			}
			else
			{
				Print("FreeRiskReward: no se pudo leer el precio actual, se envia como Limit por defecto.");
			}

			double limitPrice	= orderType == OrderType.Limit ? entryPrice : 0;
			double stopPrice	= orderType == OrderType.StopMarket ? entryPrice : 0;

			// El parametro "name" debe ser exactamente "Entry" para que StartAtmStrategy
			// pueda atar la orden a la plantilla ATM (requisito de NinjaTrader, no documentado
			// de forma obvia, pero necesario).
			Order entryOrder = account.CreateOrder(AttachedTo.Instrument, action, orderType, OrderEntry.Automated,
				TimeInForce.Day, qty, limitPrice, stopPrice, string.Empty, "Entry", Core.Globals.MaxDate, null);

			NinjaTrader.NinjaScript.AtmStrategy atm = ownerChart.ChartTrader.AtmStrategy;
			if (atm != null)
				NinjaTrader.NinjaScript.AtmStrategy.StartAtmStrategy(atm, entryOrder);
			else
				account.Submit(new[] { entryOrder });

			Print(string.Format("FreeRiskReward: orden {0} {1} enviada. Qty={2} Precio={3} ATM={4}",
				isBuy ? "COMPRA" : "VENTA", orderType, qty, entryPrice, atm != null ? "si" : "no (Ninguno seleccionado)"));
		}

		#endregion

		#region Texto

		private void DrawLabel(string text, double y, Stroke stroke, ChartControl chartControl, ChartPanel chartPanel, double leftX, double rightX, int lineOffset = 0)
		{
			if (TextAlignment == TextLocation.Off || string.IsNullOrEmpty(text))
				return;

			SimpleFont font = chartControl.Properties.LabelFont ?? new SimpleFont();

			using (SharpDX.DirectWrite.TextFormat textFormat = font.ToDirectWriteTextFormat())
			{
				textFormat.TextAlignment	= SharpDX.DirectWrite.TextAlignment.Leading;
				textFormat.WordWrapping		= SharpDX.DirectWrite.WordWrapping.NoWrap;

				using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, textFormat, chartPanel.W, textFormat.FontSize))
				{
					double width = layout.Metrics.Width;
					double x;

					switch (TextAlignment)
					{
						case TextLocation.InsideRight:
							x = rightX - width;
							break;
						case TextLocation.ExtremeLeft:
							x = IsExtendedLinesLeft ? chartPanel.X : leftX;
							break;
						case TextLocation.ExtremeRight:
							x = IsExtendedLinesRight ? chartPanel.X + chartPanel.W - width : rightX - width;
							break;
						default: // InsideLeft y cualquier otro
							x = leftX;
							break;
					}

					RenderTarget.DrawTextLayout(new SharpDX.Vector2((float)x, (float)(y + lineOffset * layout.Metrics.Height)), layout, stroke.BrushDX, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
				}
			}
		}

		#endregion

		#region Interaccion (mouse / cursor)

		public override Cursor GetCursor(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, Point point)
		{
			if (DrawingState == DrawingState.Normal && DrawTarget
				&& (RectContains(GetBuyButtonRect(chartPanel), point) || RectContains(GetSellButtonRect(chartPanel), point)))
				return Cursors.Hand;

			switch (DrawingState)
			{
				case DrawingState.Building:	return Cursors.Pen;
				case DrawingState.Moving:	return IsLocked ? Cursors.No : Cursors.SizeAll;
				case DrawingState.Editing:	return IsLocked ? Cursors.No : (editingAnchor == EntryAnchor ? Cursors.SizeNESW : Cursors.SizeNWSE);
				default:
					Point entryPoint = EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);

					ChartAnchor closest = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
					if (closest != null)
						return IsLocked ? Cursors.Arrow : (closest == EntryAnchor ? Cursors.SizeNESW : Cursors.SizeNWSE);

					Point	stopPoint		= RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
					Vector	anchorsVector	= stopPoint - entryPoint;

					if (MathHelper.IsPointAlongVector(point, entryPoint, anchorsVector, cursorSensitivity))
						return IsLocked ? Cursors.Arrow : Cursors.SizeAll;

					if (!DrawTarget)
						return null;

					Point	targetPoint	= RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
					Vector	targetVec	= targetPoint - entryPoint;
					return MathHelper.IsPointAlongVector(point, entryPoint, targetVec, cursorSensitivity) ? (IsLocked ? Cursors.Arrow : Cursors.SizeAll) : null;
			}
		}

		public override void OnMouseDown(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			switch (DrawingState)
			{
				case DrawingState.Building:
					if (EntryAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(EntryAnchor);
						dataPoint.CopyDataValues(RiskAnchor);
						EntryAnchor.IsEditing = false;
					}
					else if (RiskAnchor.IsEditing)
					{
						dataPoint.CopyDataValues(RiskAnchor);
						RiskAnchor.IsEditing = false;
						SetReward();
						RewardAnchor.Time		= EntryAnchor.Time;
						RewardAnchor.SlotIndex	= EntryAnchor.SlotIndex;
						RewardAnchor.IsEditing	= false;
						quantityDirty			= true;
					}

					if (!EntryAnchor.IsEditing && !RiskAnchor.IsEditing && !RewardAnchor.IsEditing)
					{
						DrawingState	= DrawingState.Normal;
						IsSelected		= false;
					}
					break;

				case DrawingState.Normal:
					Point point = dataPoint.GetPoint(chartControl, chartPanel, chartScale);

					if (DrawTarget)
					{
						if (RectContains(GetBuyButtonRect(chartPanel), point))
						{
							SendChartTraderOrder(chartControl, true);
							return;
						}
						if (RectContains(GetSellButtonRect(chartPanel), point))
						{
							SendChartTraderOrder(chartControl, false);
							return;
						}
					}

					editingAnchor = GetClosestAnchor(chartControl, chartPanel, chartScale, cursorSensitivity, point);
					if (editingAnchor != null)
					{
						editingAnchor.IsEditing	= true;
						DrawingState			= DrawingState.Editing;
					}
					else if (GetCursor(chartControl, chartPanel, chartScale, point) == null)
						IsSelected = false; // click fuera
					else
						DrawingState = DrawingState.Moving; // click sobre una linea
					break;
			}
		}

		public override void OnMouseMove(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (IsLocked && DrawingState != DrawingState.Building || !IsVisible)
				return;

			if (DrawingState == DrawingState.Building)
			{
				if (EntryAnchor.IsEditing)
					dataPoint.CopyDataValues(EntryAnchor);
				else if (RiskAnchor.IsEditing)
					dataPoint.CopyDataValues(RiskAnchor);
				else if (RewardAnchor.IsEditing)
					dataPoint.CopyDataValues(RewardAnchor);
			}
			else if (DrawingState == DrawingState.Editing && editingAnchor != null)
			{
				dataPoint.CopyDataValues(editingAnchor);
				if (editingAnchor != EntryAnchor && Ratio.ApproxCompare(0) != 0)
				{
					if (editingAnchor != RewardAnchor)
						SetReward();	// moviste el stop  -> recalcula el target
					else
						SetRisk();		// moviste el target -> recalcula el stop
				}
				quantityDirty = true;
			}
			else if (DrawingState == DrawingState.Moving)
			{
				foreach (ChartAnchor anchor in Anchors)
					anchor.MoveAnchor(InitialMouseDownAnchor, dataPoint, chartControl, chartPanel, chartScale, this);
			}
		}

		public override void OnMouseUp(ChartControl chartControl, ChartPanel chartPanel, ChartScale chartScale, ChartAnchor dataPoint)
		{
			if (DrawingState == DrawingState.Building)
				return;

			if (DrawingState == DrawingState.Editing || DrawingState == DrawingState.Moving)
				DrawingState = DrawingState.Normal;

			if (editingAnchor != null)
			{
				if (editingAnchor == EntryAnchor)
					SetReward();
				editingAnchor.IsEditing = false;
				quantityDirty = true;
			}
			editingAnchor = null;
		}

		#endregion

		#region Seleccion, escala y alertas

		public override Point[] GetSelectionPoints(ChartControl chartControl, ChartScale chartScale)
		{
			ChartPanel	chartPanel	= chartControl.ChartPanels[chartScale.PanelIndex];
			Point		entryPoint	= EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point		stopPoint	= RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);

			if (!DrawTarget)
				return new[] { entryPoint, stopPoint };

			Point targetPoint = RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);

			// Se agregan las esquinas de los botones Buy/Sell para que queden dentro de la
			// "caja" que NinjaTrader usa para decidir si el mouse esta sobre esta herramienta.
			SharpDX.RectangleF	buyRect		= GetBuyButtonRect(chartPanel);
			SharpDX.RectangleF	sellRect	= GetSellButtonRect(chartPanel);

			return new[]
			{
				entryPoint, stopPoint, targetPoint,
				new Point(buyRect.X, buyRect.Y), new Point(buyRect.X + buyRect.Width, buyRect.Y + buyRect.Height),
				new Point(sellRect.X, sellRect.Y), new Point(sellRect.X + sellRect.Width, sellRect.Y + sellRect.Height)
			};
		}

		public override bool IsVisibleOnChart(ChartControl chartControl, ChartScale chartScale, DateTime firstTimeOnChart, DateTime lastTimeOnChart)
		{
			return DrawingState == DrawingState.Building || Anchors.Any(a => a.Time >= firstTimeOnChart && a.Time <= lastTimeOnChart);
		}

		public override void OnCalculateMinMax()
		{
			MinValue = double.MaxValue;
			MaxValue = double.MinValue;

			if (!IsVisible)
				return;

			if (Anchors.Any(a => !a.IsEditing))
				foreach (ChartAnchor anchor in Anchors)
				{
					if (anchor == RewardAnchor && !DrawTarget)
						continue;

					MinValue = Math.Min(anchor.Price, MinValue);
					MaxValue = Math.Max(anchor.Price, MaxValue);
				}
		}

		public override IEnumerable<AlertConditionItem> GetAlertConditionItems()
		{
			return Anchors.Select(anchor => new AlertConditionItem
			{
				Name					= anchor.DisplayName,
				ShouldOnlyDisplayName	= true,
				Tag						= anchor
			});
		}

		public override bool IsAlertConditionTrue(AlertConditionItem conditionItem, Condition condition, ChartAlertValue[] values, ChartControl chartControl, ChartScale chartScale)
		{
			ChartAnchor chartAnchor = conditionItem.Tag as ChartAnchor;
			if (chartAnchor == null)
				return false;

			ChartPanel	chartPanel	= chartControl.ChartPanels[PanelIndex];
			double		alertY		= chartScale.GetYByValue(chartAnchor.Price);
			Point		entryPoint	= EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point		stopPoint	= RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point		targetPoint	= RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);
			double		anchorMinX	= DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Min() : new[] { entryPoint.X, stopPoint.X }.Min();
			double		anchorMaxX	= DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Max() : new[] { entryPoint.X, stopPoint.X }.Max();
			double		lineStartX	= IsExtendedLinesLeft ? chartPanel.X : anchorMinX;
			double		lineEndX	= IsExtendedLinesRight ? chartPanel.X + chartPanel.W : anchorMaxX;

			double firstBarX = chartControl.GetXByTime(values[0].Time);
			double firstBarY = chartScale.GetYByValue(values[0].Value);

			if (lineEndX < firstBarX)
				return false;

			Point lineStartPoint	= new Point(lineStartX, alertY);
			Point lineEndPoint		= new Point(lineEndX, alertY);
			Point barPoint			= new Point(firstBarX, firstBarY);

			MathHelper.PointLineLocation pointLocation = MathHelper.GetPointLineLocation(lineStartPoint, lineEndPoint, barPoint);

			switch (condition)
			{
				case Condition.Greater:			return pointLocation == MathHelper.PointLineLocation.LeftOrAbove;
				case Condition.GreaterEqual:	return pointLocation == MathHelper.PointLineLocation.LeftOrAbove || pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.Less:			return pointLocation == MathHelper.PointLineLocation.RightOrBelow;
				case Condition.LessEqual:		return pointLocation == MathHelper.PointLineLocation.RightOrBelow || pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.Equals:			return pointLocation == MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.NotEqual:		return pointLocation != MathHelper.PointLineLocation.DirectlyOnLine;
				case Condition.CrossAbove:
				case Condition.CrossBelow:
					Predicate<ChartAlertValue> predicate = v =>
					{
						double barX = chartControl.GetXByTime(v.Time);
						double barY = chartScale.GetYByValue(v.Value);
						MathHelper.PointLineLocation ptLocation = MathHelper.GetPointLineLocation(lineStartPoint, lineEndPoint, new Point(barX, barY));
						if (condition == Condition.CrossAbove)
							return ptLocation == MathHelper.PointLineLocation.LeftOrAbove;
						return ptLocation == MathHelper.PointLineLocation.RightOrBelow;
					};
					return MathHelper.DidPredicateCross(values, predicate);
			}
			return false;
		}

		#endregion

		#region Render

		public override void OnRender(ChartControl chartControl, ChartScale chartScale)
		{
			if (!IsVisible || Master == null)
				return;
			if (Anchors.All(a => a.IsEditing))
				return;

			if (needsRatioUpdate && DrawTarget)
				SetReward();

			ChartPanel	chartPanel	= chartControl.ChartPanels[PanelIndex];
			Point		entryPoint	= EntryAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point		stopPoint	= RiskAnchor.GetPoint(chartControl, chartPanel, chartScale);
			Point		targetPoint	= RewardAnchor.GetPoint(chartControl, chartPanel, chartScale);

			AnchorLineStroke.RenderTarget		= RenderTarget;
			EntryLineStroke.RenderTarget		= RenderTarget;
			StopLineStroke.RenderTarget			= RenderTarget;
			TargetLineStroke.RenderTarget		= RenderTarget;
			StopLineStrokeBack.RenderTarget		= RenderTarget;
			TargetLineStrokeBack.RenderTarget	= RenderTarget;

			RenderTarget.AntialiasMode = SharpDX.Direct2D1.AntialiasMode.PerPrimitive;

			// linea que une entry con stop
			RenderTarget.DrawLine(entryPoint.ToVector2(), stopPoint.ToVector2(), AnchorLineStroke.BrushDX, AnchorLineStroke.Width, AnchorLineStroke.StrokeStyle);

			double anchorMinX	= DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Min() : new[] { entryPoint.X, stopPoint.X }.Min();
			double anchorMaxX	= DrawTarget ? new[] { entryPoint.X, stopPoint.X, targetPoint.X }.Max() : new[] { entryPoint.X, stopPoint.X }.Max();
			double lineStartX	= IsExtendedLinesLeft ? chartPanel.X : anchorMinX;
			double lineEndX		= IsExtendedLinesRight ? chartPanel.X + chartPanel.W : anchorMaxX;

			// limites horizontales para ubicar el texto
			double textLeftX	= Math.Min(entryPoint.X, stopPoint.X);
			double textRightX	= Math.Max(entryPoint.X, stopPoint.X);

			SharpDX.Direct2D1.Brush brush;

			if (!DrawTarget)
			{
				// mientras se dibuja el stop: solo entry y stop
				brush = IsInHitTest ? chartControl.SelectionBrush : EntryLineStroke.BrushDX;
				RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)entryPoint.Y), new SharpDX.Vector2((float)lineEndX, (float)entryPoint.Y), brush, EntryLineStroke.Width, EntryLineStroke.StrokeStyle);
				brush = IsInHitTest ? chartControl.SelectionBrush : StopLineStroke.BrushDX;
				RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)stopPoint.Y), new SharpDX.Vector2((float)lineEndX, (float)stopPoint.Y), brush, StopLineStroke.Width, StopLineStroke.StrokeStyle);
				return;
			}

			double entryY	= entryPoint.Y;
			double stopY	= stopPoint.Y;
			double targetY	= targetPoint.Y;

			// linea que une entry con target
			brush = IsInHitTest ? chartControl.SelectionBrush : AnchorLineStroke.BrushDX;
			RenderTarget.DrawLine(entryPoint.ToVector2(), targetPoint.ToVector2(), brush, AnchorLineStroke.Width, AnchorLineStroke.StrokeStyle);

			// zonas sombreadas (no en hit test, para no bloquear clicks en el grafico)
			if (!IsInHitTest)
			{
				float x = (float)lineStartX;
				float w = (float)(lineEndX - lineStartX);

				RenderTarget.FillRectangle(new SharpDX.RectangleF(x, (float)Math.Min(entryY, stopY), w, (float)Math.Abs(stopY - entryY)), StopLineStrokeBack.BrushDX);
				RenderTarget.FillRectangle(new SharpDX.RectangleF(x, (float)Math.Min(entryY, targetY), w, (float)Math.Abs(targetY - entryY)), TargetLineStrokeBack.BrushDX);
			}

			// target
			brush = IsInHitTest ? chartControl.SelectionBrush : TargetLineStroke.BrushDX;
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)targetY), new SharpDX.Vector2((float)lineEndX, (float)targetY), brush, TargetLineStroke.Width, TargetLineStroke.StrokeStyle);

			// parciales 1:1, 1:2 ... hasta el ultimo entero antes del target
			if (ShowPartials && Ratio > 1)
			{
				double entryPrice	= Round(EntryAnchor.Price);
				double riskPrice	= entryPrice - Round(RiskAnchor.Price);
				int whole			= Math.Min((int)Math.Floor(Ratio + 1e-9), 50);

				for (int i = 1; i <= whole; i++)
				{
					if (Math.Abs(i - Ratio) < 1e-9)
						continue; // este nivel es el target, ya esta dibujado

					double y = chartScale.GetYByValue(entryPrice + riskPrice * i);
					RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)y), new SharpDX.Vector2((float)lineEndX, (float)y), brush, TargetLineStroke.Width, TargetLineStroke.StrokeStyle);
					DrawLabel(TargetText(i), y, TargetLineStroke, chartControl, chartPanel, textLeftX, textRightX);
				}
			}

			// entry
			brush = IsInHitTest ? chartControl.SelectionBrush : EntryLineStroke.BrushDX;
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)entryY), new SharpDX.Vector2((float)lineEndX, (float)entryY), brush, EntryLineStroke.Width, EntryLineStroke.StrokeStyle);

			// stop
			brush = IsInHitTest ? chartControl.SelectionBrush : StopLineStroke.BrushDX;
			RenderTarget.DrawLine(new SharpDX.Vector2((float)lineStartX, (float)stopY), new SharpDX.Vector2((float)lineEndX, (float)stopY), brush, StopLineStroke.Width, StopLineStroke.StrokeStyle);

			// money entry -> extreme lines: above the top line, below the bottom line
			bool targetOnTop = targetY < stopY;
			DrawLabel(MoneyText(targetOnTop ? RewardAnchor.Price : RiskAnchor.Price), Math.Min(targetY, stopY), targetOnTop ? TargetLineStroke : StopLineStroke, chartControl, chartPanel, textLeftX, textRightX, -1);
			DrawLabel(MoneyText(targetOnTop ? RiskAnchor.Price : RewardAnchor.Price), Math.Max(targetY, stopY), targetOnTop ? StopLineStroke : TargetLineStroke, chartControl, chartPanel, textLeftX, textRightX);

			if (quantityDirty)
			{
				quantityDirty = false;
				ApplyChartTraderQuantity(chartControl);
			}

			DrawTradeButtons(chartControl, chartPanel);
		}

		// Botones fijos abajo al centro del panel (coordenadas de pantalla,
		// no de precio), visibles solo cuando el dibujo esta completo (Entry+Stop+Target).
		// IMPORTANTE: el relleno se dibuja en AMBOS pases (normal e hit-test) para que
		// NinjaTrader detecte el clic sobre ellos; solo el texto se omite en el hit-test.
		private void DrawTradeButtons(ChartControl chartControl, ChartPanel chartPanel)
		{
			if (!DrawTarget)
				return;

			SharpDX.RectangleF buyRect  = GetBuyButtonRect(chartPanel);
			SharpDX.RectangleF sellRect = GetSellButtonRect(chartPanel);

			if (IsInHitTest)
			{
				RenderTarget.FillRectangle(buyRect, chartControl.SelectionBrush);
				RenderTarget.FillRectangle(sellRect, chartControl.SelectionBrush);
				return;
			}

			using (SharpDX.Direct2D1.SolidColorBrush buyFill  = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0.10f, 0.55f, 0.30f, 0.95f)))
			using (SharpDX.Direct2D1.SolidColorBrush sellFill = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(0.70f, 0.10f, 0.15f, 0.95f)))
			using (SharpDX.Direct2D1.SolidColorBrush textFill = new SharpDX.Direct2D1.SolidColorBrush(RenderTarget, new SharpDX.Color4(1f, 1f, 1f, 1f)))
			{
				RenderTarget.FillRectangle(buyRect, buyFill);
				RenderTarget.FillRectangle(sellRect, sellFill);

				DrawButtonLabel("COMPRAR", buyRect, textFill);
				DrawButtonLabel("VENDER", sellRect, textFill);
			}
		}

		private void DrawButtonLabel(string text, SharpDX.RectangleF rect, SharpDX.Direct2D1.Brush brush)
		{
			SimpleFont font = new SimpleFont("Arial", 11) { Bold = true };

			using (SharpDX.DirectWrite.TextFormat textFormat = font.ToDirectWriteTextFormat())
			{
				textFormat.TextAlignment		= SharpDX.DirectWrite.TextAlignment.Center;
				textFormat.ParagraphAlignment	= SharpDX.DirectWrite.ParagraphAlignment.Center;

				using (SharpDX.DirectWrite.TextLayout layout = new SharpDX.DirectWrite.TextLayout(Core.Globals.DirectWriteFactory, text, textFormat, rect.Width, rect.Height))
					RenderTarget.DrawTextLayout(new SharpDX.Vector2(rect.X, rect.Y), layout, brush, SharpDX.Direct2D1.DrawTextOptions.NoSnap);
			}
		}

		// Pone en el Chart Trader los contratos calculados (redondeo hacia abajo para no pasar del riesgo maximo)
		private void ApplyChartTraderQuantity(ChartControl chartControl)
		{
			if (!AdjustChartTraderQty || chartControl == null)
				return;

			int qty = GetOrderQuantity();

			chartControl.Dispatcher.InvokeAsync((Action)(() =>
			{
				Window chartWindow = Window.GetWindow(chartControl.Parent);
				if (chartWindow == null)
					return;

				QuantityUpDown selector = chartWindow.FindFirst("ChartTraderControlQuantitySelector") as QuantityUpDown;
				if (selector != null)
					selector.Value = qty;
			}));
		}

		#endregion

		#region Estado y calculo de target / stop

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Description				= "Risk/Reward con contratos calculados segun perdida maxima en USD.";
				Name					= "Risk Reward Free";

				Ratio					= 3;
				StopLoss				= 500;
				MaxContracts			= 20;
				DisplayUnit				= ValueUnit.Currency;
				TextAlignment			= TextLocation.ExtremeLeft;
				ShowPartials			= true;
				AdjustChartTraderQty	= true;
				IsExtendedLinesLeft		= false;
				IsExtendedLinesRight	= false;

				AnchorLineStroke		= new Stroke(Brushes.DarkGray,	DashStyleHelper.Solid, 1f, 50);
				EntryLineStroke			= new Stroke(Brushes.Goldenrod,	DashStyleHelper.Solid, 2f);
				StopLineStroke			= new Stroke(Brushes.Crimson,	DashStyleHelper.Solid, 2f);
				TargetLineStroke		= new Stroke(Brushes.SeaGreen,	DashStyleHelper.Solid, 2f);
				StopLineStrokeBack		= new Stroke(Brushes.Crimson,	DashStyleHelper.Solid, 2f, 20);
				TargetLineStrokeBack	= new Stroke(Brushes.SeaGreen,	DashStyleHelper.Solid, 2f, 20);

				EntryAnchor				= new ChartAnchor { IsEditing = true, DrawingTool = this, DisplayName = "Entry" };
				RiskAnchor				= new ChartAnchor { IsEditing = true, DrawingTool = this, DisplayName = "Stop" };
				RewardAnchor			= new ChartAnchor { IsEditing = true, DrawingTool = this, DisplayName = "Target" };
			}
		}

		// target = entry + (entry - stop) * ratio
		[EditorBrowsable(EditorBrowsableState.Never)]
		public void SetReward()
		{
			if (Anchors == null || AttachedTo == null)
				return;

			double entryPrice	= Round(EntryAnchor.Price);
			double stopPrice	= Round(RiskAnchor.Price);
			double risk			= entryPrice - stopPrice;

			RewardAnchor.Price		= Round(entryPrice + risk * Ratio);
			RewardAnchor.IsEditing	= false;
			needsRatioUpdate		= false;
		}

		// stop = entry - (target - entry) / ratio
		[EditorBrowsable(EditorBrowsableState.Never)]
		public void SetRisk()
		{
			if (Anchors == null || AttachedTo == null)
				return;

			double entryPrice	= Round(EntryAnchor.Price);
			double targetPrice	= Round(RewardAnchor.Price);
			double reward		= targetPrice - entryPrice;

			RiskAnchor.Price		= Round(entryPrice - reward / Ratio);
			RiskAnchor.IsEditing	= false;
			needsRatioUpdate		= false;
		}

		#endregion
	}
}
