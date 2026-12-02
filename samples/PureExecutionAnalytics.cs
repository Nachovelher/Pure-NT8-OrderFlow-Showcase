//
// PureExecutionAnalytics - Motor compartido de calidad de ejecucion (slippage y adverse selection)
//
// Mide el coste real de ejecucion en lugar de asumir CostTicks fijos:
//   - SlippageVsTouchTicks: deslizamiento adverso (> 0) respecto al mejor nivel (Ask en compra, Bid en venta).
//   - SlippageVsMidTicks:   coste efectivo vs punto medio (medio spread + impacto).
//   - Markout (+1s, +5s, +30s): movimiento en ticks A FAVOR tras el fill; negativo indica
//     seleccion adversa (entrar justo cuando el flujo contrario barre el nivel).
//
// C# puro sin dependencias de NinjaTrader: 100% testeable fuera de NT8.
// Instalacion: Documents\NinjaTrader 8\bin\Custom\AddOns\ y F5.
//
using System;
using System.Collections.Generic;

namespace NinjaTrader.NinjaScript.AddOns
{
	public struct PureExecutionFill
	{
		public string	Instrument;
		public DateTime	Time;
		public int		Side;					// +1 compra, -1 venta
		public int		Quantity;
		public double	FillPrice;
		public double	RefBid;
		public double	RefAsk;
		public double	TickSize;
		public double	SlippageVsTouchTicks;	// > 0 adverso, < 0 mejora de precio
		public double	SlippageVsMidTicks;		// coste efectivo respecto al mid
		public bool		HasMarkout1s;
		public bool		HasMarkout5s;
		public bool		HasMarkout30s;
		public double	Markout1sTicks;			// > 0 favorable, < 0 seleccion adversa
		public double	Markout5sTicks;
		public double	Markout30sTicks;
		public string	Tag;
	}

	public sealed class PureExecutionStats
	{
		public int		FillCount;
		public long		TotalContracts;
		public double	SlippageTouchSum;
		public double	SlippageMidSum;
		public int		Markout1sCount;
		public double	Markout1sSum;
		public int		Markout5sCount;
		public double	Markout5sSum;
		public int		Markout30sCount;
		public double	Markout30sSum;

		public double MeanSlippageTouchTicks	=> FillCount > 0 ? SlippageTouchSum / FillCount : 0;
		public double MeanSlippageMidTicks		=> FillCount > 0 ? SlippageMidSum / FillCount : 0;
		public double MeanMarkout1sTicks		=> Markout1sCount > 0 ? Markout1sSum / Markout1sCount : 0;
		public double MeanMarkout5sTicks		=> Markout5sCount > 0 ? Markout5sSum / Markout5sCount : 0;
		public double MeanMarkout30sTicks		=> Markout30sCount > 0 ? Markout30sSum / Markout30sCount : 0;

		// Coste estimado de ida y vuelta (2 * coste efectivo medio vs mid, minimo 0).
		public double EstimatedRoundTripCostTicks => Math.Max(0.0, 2.0 * MeanSlippageMidTicks);

		public PureExecutionStats Clone()
		{
			return (PureExecutionStats)MemberwiseClone();
		}
	}

	public class PureExecutionAnalytics
	{
		private const int MaxPendingMarkouts	= 512;
		private const int MaxRecentFills		= 200;

		private sealed class PendingMarkout
		{
			public PureExecutionFill Fill;
			public int HistoryIndex;
		}

		private static readonly Lazy<PureExecutionAnalytics> sharedInstance = new Lazy<PureExecutionAnalytics>(() => new PureExecutionAnalytics());
		public static PureExecutionAnalytics Shared => sharedInstance.Value;

		private readonly object										sync		= new object();
		private readonly Dictionary<string, PureExecutionStats>		byInst		= new Dictionary<string, PureExecutionStats>(StringComparer.Ordinal);
		private readonly Dictionary<string, List<PendingMarkout>>	pending		= new Dictionary<string, List<PendingMarkout>>(StringComparer.Ordinal);
		private readonly List<PureExecutionFill>					recent		= new List<PureExecutionFill>(MaxRecentFills);
		private readonly PureExecutionStats							globalStats	= new PureExecutionStats();

		public PureExecutionFill RecordFill(string instrument, int side, int quantity, double fillPrice,
											double refBid, double refAsk, double tickSize, DateTime time, string tag = null)
		{
			int normSide	= side > 0 ? 1 : side < 0 ? -1 : 0;
			double tick		= tickSize > 0 ? tickSize : 1.0;
			double touch	= 0;
			double mid		= 0;

			if (refBid > 0 && refAsk > 0 && refAsk >= refBid)
			{
				touch	= normSide > 0 ? refAsk : refBid;
				mid		= (refBid + refAsk) * 0.5;
			}
			else if (normSide > 0 && refAsk > 0)
			{
				touch	= refAsk;
				mid		= refAsk;
			}
			else if (normSide < 0 && refBid > 0)
			{
				touch	= refBid;
				mid		= refBid;
			}

			double slipTouch	= touch > 0 && normSide != 0 ? normSide * (fillPrice - touch) / tick : 0.0;
			double slipMid		= mid > 0 && normSide != 0 ? normSide * (fillPrice - mid) / tick : 0.0;

			PureExecutionFill fill = new PureExecutionFill
			{
				Instrument				= instrument ?? string.Empty,
				Time					= time,
				Side					= normSide,
				Quantity				= Math.Max(0, quantity),
				FillPrice				= fillPrice,
				RefBid					= refBid,
				RefAsk					= refAsk,
				TickSize				= tick,
				SlippageVsTouchTicks	= slipTouch,
				SlippageVsMidTicks		= slipMid,
				Tag						= tag
			};

			lock (sync)
			{
				AccumulateFill(globalStats, fill);
				if (!string.IsNullOrEmpty(fill.Instrument))
				{
					if (!byInst.TryGetValue(fill.Instrument, out PureExecutionStats instStats))
						byInst[fill.Instrument] = instStats = new PureExecutionStats();
					AccumulateFill(instStats, fill);
				}

				if (recent.Count >= MaxRecentFills)
					recent.RemoveAt(0);
				recent.Add(fill);
				int histIdx = recent.Count - 1;

				if (!string.IsNullOrEmpty(fill.Instrument) && normSide != 0 && fillPrice > 0)
				{
					if (!pending.TryGetValue(fill.Instrument, out List<PendingMarkout> list))
						pending[fill.Instrument] = list = new List<PendingMarkout>();
					list.Add(new PendingMarkout { Fill = fill, HistoryIndex = histIdx });
					if (list.Count > MaxPendingMarkouts)
						list.RemoveAt(0);
				}
			}

			return fill;
		}

		// Actualiza markouts post-fill (+1s, +5s, +30s) con el precio vigente (mid o last).
		public void UpdateMarketPrice(string instrument, double price, DateTime now)
		{
			if (string.IsNullOrEmpty(instrument) || price <= 0)
				return;

			lock (sync)
			{
				if (!pending.TryGetValue(instrument, out List<PendingMarkout> list) || list.Count == 0)
					return;

				byInst.TryGetValue(instrument, out PureExecutionStats instStats);

				for (int i = list.Count - 1; i >= 0; i--)
				{
					PendingMarkout pm = list[i];
					double age = (now - pm.Fill.Time).TotalSeconds;
					if (age < 1.0)
						continue;

					double favorableTicks = pm.Fill.Side * (price - pm.Fill.FillPrice) / pm.Fill.TickSize;

					if (!pm.Fill.HasMarkout1s && age >= 1.0)
					{
						pm.Fill.HasMarkout1s	= true;
						pm.Fill.Markout1sTicks	= favorableTicks;
						globalStats.Markout1sCount++;
						globalStats.Markout1sSum += favorableTicks;
						if (instStats != null) { instStats.Markout1sCount++; instStats.Markout1sSum += favorableTicks; }
					}

					if (!pm.Fill.HasMarkout5s && age >= 5.0)
					{
						pm.Fill.HasMarkout5s	= true;
						pm.Fill.Markout5sTicks	= favorableTicks;
						globalStats.Markout5sCount++;
						globalStats.Markout5sSum += favorableTicks;
						if (instStats != null) { instStats.Markout5sCount++; instStats.Markout5sSum += favorableTicks; }
					}

					if (!pm.Fill.HasMarkout30s && age >= 30.0)
					{
						pm.Fill.HasMarkout30s	= true;
						pm.Fill.Markout30sTicks	= favorableTicks;
						globalStats.Markout30sCount++;
						globalStats.Markout30sSum += favorableTicks;
						if (instStats != null) { instStats.Markout30sCount++; instStats.Markout30sSum += favorableTicks; }
						list.RemoveAt(i);
					}
				}
			}
		}

		public PureExecutionStats GetGlobalStats()
		{
			lock (sync)
				return globalStats.Clone();
		}

		public PureExecutionStats GetInstrumentStats(string instrument)
		{
			if (string.IsNullOrEmpty(instrument))
				return new PureExecutionStats();
			lock (sync)
				return byInst.TryGetValue(instrument, out PureExecutionStats s) ? s.Clone() : new PureExecutionStats();
		}

		public List<PureExecutionFill> GetRecentFills(int maxCount = 50)
		{
			lock (sync)
			{
				int count = Math.Min(Math.Max(0, maxCount), recent.Count);
				List<PureExecutionFill> copy = new List<PureExecutionFill>(count);
				for (int i = recent.Count - count; i < recent.Count; i++)
					copy.Add(recent[i]);
				return copy;
			}
		}

		public void Reset()
		{
			lock (sync)
			{
				byInst.Clear();
				pending.Clear();
				recent.Clear();
				globalStats.FillCount		= 0;
				globalStats.TotalContracts	= 0;
				globalStats.SlippageTouchSum = 0;
				globalStats.SlippageMidSum	= 0;
				globalStats.Markout1sCount	= 0;
				globalStats.Markout1sSum	= 0;
				globalStats.Markout5sCount	= 0;
				globalStats.Markout5sSum	= 0;
				globalStats.Markout30sCount	= 0;
				globalStats.Markout30sSum	= 0;
			}
		}

		private static void AccumulateFill(PureExecutionStats stats, PureExecutionFill fill)
		{
			stats.FillCount++;
			stats.TotalContracts	+= fill.Quantity;
			stats.SlippageTouchSum	+= fill.SlippageVsTouchTicks;
			stats.SlippageMidSum	+= fill.SlippageVsMidTicks;
		}
	}
}
