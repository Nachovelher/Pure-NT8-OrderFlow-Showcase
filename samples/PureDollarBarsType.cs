//
// PureDollarBarsType - Barras de Volumen Monetario / Nocional (Dollar Bars, Lopez de Prado)
//
// Cierra una barra cada vez que se negocian Value miles de dolares nocionales
// (Sigma precio * volumen * PointValue >= Value * 1000).
//
// Por que importan: a diferencia de las Volume Bars nativas, se auto-ajustan cuando el
// activo sube o baja de precio a lo largo de varios anos (p. ej. MNQ en 15.000 vs 25.000,
// o MGC en 1.800 vs 2.800), produciendo retornos mas estacionarios y con OHLC 100% real.
//
// Guia rapida de Value ($K):
//   - MES (~$35k/contrato): 35000 = ~1000 contratos/vela ($35M nocional)
//   - MNQ (~$50k/contrato): 50000 = ~1000 contratos/vela ($50M nocional)
//   - MGC (~$27k/contrato): 15000 = ~550 contratos/vela ($15M nocional)
//
// Instalacion: Documents\NinjaTrader 8\bin\Custom\BarsTypes\ y F5.
//
#region Using declarations
using System;
using NinjaTrader.Cbi;
using NinjaTrader.Data;
#endregion

namespace NinjaTrader.NinjaScript.BarsTypes
{
	public class PureDollarBarsType : BarsType
	{
		private const BarsPeriodType CustomPeriodType = (BarsPeriodType)911;

		private double	curDollars;
		private double	thresholdDollars;
		private bool	barClosed;

		public override void ApplyDefaultBasePeriodValue(BarsPeriod period) { }

		public override void ApplyDefaultValue(BarsPeriod period)
		{
			period.Value = 50000;	// $50,000K = $50M nocional por barra
		}

		public override string ChartLabel(DateTime time)
		{
			return time.ToString("T", Core.Globals.GeneralOptions.CurrentCulture);
		}

		public override int GetInitialLookBackDays(BarsPeriod barsPeriod, TradingHours tradingHours, int barsBack)
		{
			return 2;
		}

		public override double GetPercentComplete(Bars bars, DateTime now)
		{
			if (bars == null || bars.Count == 0 || thresholdDollars <= 0)
				return 0;

			return Math.Min(1.0, curDollars / thresholdDollars);
		}

		protected override void OnDataPoint(Bars bars, double open, double high, double low, double close,
			DateTime time, long volume, bool isBar, double bid, double ask)
		{
			if (SessionIterator == null)
				SessionIterator = new SessionIterator(bars);

			bool isNewSession = SessionIterator.IsNewSession(time, isBar);
			if (isNewSession)
				SessionIterator.GetNextSession(time, isBar);

			thresholdDollars = Math.Max(1.0, bars.BarsPeriod.Value) * 1000.0;

			double normVol = bars.Instrument.MasterInstrument.InstrumentType == InstrumentType.CryptoCurrency
				? Core.Globals.ToCryptocurrencyVolume(volume)
				: volume;

			double pointValue = bars.Instrument.MasterInstrument.PointValue;
			if (!(pointValue > 0))
				pointValue = 1.0;

			double tickDollars = Math.Abs(close) * Math.Max(0, normVol) * pointValue;

			if (bars.Count == 0 || (bars.IsResetOnNewTradingDay && isNewSession))
			{
				curDollars	= tickDollars;
				barClosed	= curDollars >= thresholdDollars;
				AddBar(bars, close, close, close, close, time, volume);
				bars.LastPrice = close;
				return;
			}

			if (barClosed)
			{
				curDollars	= tickDollars;
				barClosed	= curDollars >= thresholdDollars;
				AddBar(bars, close, close, close, close, time, volume);
			}
			else
			{
				double barHigh = bars.GetHigh(bars.Count - 1);
				double barLow  = bars.GetLow(bars.Count - 1);
				UpdateBar(bars, close > barHigh ? close : barHigh, close < barLow ? close : barLow, close, time, volume);

				curDollars += tickDollars;
				if (curDollars >= thresholdDollars)
					barClosed = true;
			}

			bars.LastPrice = close;
		}

		protected override void OnStateChange()
		{
			if (State == State.SetDefaults)
			{
				Name		= "Pure Dollar Bars";
				BuiltFrom	= BarsPeriodType.Tick;
				BarsPeriod	= new BarsPeriod { BarsPeriodType = CustomPeriodType, Value = 50000 };
				DaysToLoad	= 3;
				IsIntraday	= true;
				IsTimeBased	= false;
			}
			else if (State == State.Configure)
			{
				Name = BarsPeriod.Value >= 1000
					? string.Format("Pure Dollar ${0:0.##}M", BarsPeriod.Value / 1000.0)
					: string.Format("Pure Dollar ${0}K", BarsPeriod.Value);

				Properties.Remove(Properties.Find("BaseBarsPeriodType",			true));
				Properties.Remove(Properties.Find("BaseBarsPeriodValue",		true));
				Properties.Remove(Properties.Find("PointAndFigurePriceType",	true));
				Properties.Remove(Properties.Find("ReversalType",				true));
				Properties.Remove(Properties.Find("Value2",						true));

				SetPropertyName("Value", "Notional ($K)");
			}
		}
	}
}
