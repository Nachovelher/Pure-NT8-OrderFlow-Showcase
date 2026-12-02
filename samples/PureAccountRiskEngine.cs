//
// PureAccountRiskEngine - Motor puro de reglas de Prop Firm para cuentas completas (sin NT8/UI)
//
// Gestiona la contabilidad y cerrojos duros de cuenta:
//   - Trailing Drawdown (modo Intraday o EndOfDay) con pico persistido atomicamente en JSON.
//   - Daily Loss Limit (limite diario duro).
//   - Regularity Cap (% maximo del objetivo de beneficio permitido en una sola sesion).
//   - Max Total Open Contracts en todos los instrumentos de la cuenta.
//   - Blackout macro opcional via PureSessionCalendar (cambio de sesion CME a las 18:00 ET).
//
// C# puro sin dependencias de NinjaTrader ni WPF: 100% testeable fuera de NT8.
// Consumido por PurePropRiskGuardAddOn (Control Center) y disponible para estrategias.
// Instalacion: Documents\NinjaTrader 8\bin\Custom\AddOns\ y F5.
//
using System;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace NinjaTrader.NinjaScript.AddOns
{
	public enum PureTrailingDdMode
	{
		Intraday,
		EndOfDay
	}

	public enum PureRiskBreachKind
	{
		None,
		TrailingDrawdown,
		DailyLossLimit,
		RegularityCap,
		ProfitTargetReached,
		MaxContracts,
		NewsBlackout,
		ManualLock
	}

	public sealed class PureAccountRiskConfig
	{
		public string				AccountName				{ get; set; } = "Sim101";
		public PureTrailingDdMode	TrailingMode			{ get; set; } = PureTrailingDdMode.Intraday;
		public decimal				TrailingDrawdown		{ get; set; } = 2000m;
		public decimal				DailyLossLimit			{ get; set; } = 500m;
		public decimal				ProfitTarget			{ get; set; } = 3000m;
		public decimal				RegularityCapPct		{ get; set; } = 40m;
		public int					MaxTotalContracts		{ get; set; } = 4;
		public bool					EnforceNewsBlackout		{ get; set; } = false;
		public bool					Armed					{ get; set; } = false;

		public PureAccountRiskConfig Clone()
		{
			return (PureAccountRiskConfig)MemberwiseClone();
		}
	}

	public sealed class PureAccountRiskPersistedState
	{
		public string					AccountName			{ get; set; }
		public PureAccountRiskConfig	Config				{ get; set; }
		public decimal					PeakEquity			{ get; set; }
		public decimal					DayStartEquity		{ get; set; }
		public string					SessionDateKey		{ get; set; }
		public bool						DayLocked			{ get; set; }
		public bool						PermanentLocked		{ get; set; }
		public PureRiskBreachKind		LockKind			{ get; set; }
		public string					LockReason			{ get; set; }
	}

	public struct PureAccountRiskSnapshot
	{
		public string				AccountName;
		public bool					Armed;
		public bool					IsLocked;
		public bool					IsPermanentLock;
		public PureRiskBreachKind	LockKind;
		public string				LockReason;
		public decimal				NetLiquidation;
		public decimal				RealizedPnl;
		public decimal				UnrealizedPnl;
		public decimal				PeakEquity;
		public decimal				DayPnl;
		public decimal				TrailingDdRemaining;
		public decimal				DailyLossRemaining;
		public decimal				RegularityPct;
		public int					OpenContracts;
		public int					MaxContracts;
		public bool					InNewsBlackout;
		public string				BlackoutTitle;
		public bool					ShouldFlatten;
	}

	public sealed class PureAccountRiskEngine
	{
		private readonly object sync = new object();
		private PureAccountRiskConfig config;

		private bool				initialized;
		private decimal				peakEquity;
		private decimal				dayStartEquity;
		private string				sessionDateKey;
		private bool				dayLocked;
		private bool				permanentLocked;
		private PureRiskBreachKind	lockKind;
		private string				lockReason;
		private PureAccountRiskSnapshot lastSnapshot;

		public PureAccountRiskEngine(PureAccountRiskConfig initialConfig)
		{
			config = (initialConfig ?? new PureAccountRiskConfig()).Clone();
		}

		public PureAccountRiskConfig GetConfig()
		{
			lock (sync)
				return config.Clone();
		}

		public void UpdateConfig(PureAccountRiskConfig newConfig)
		{
			if (newConfig == null)
				return;

			lock (sync)
			{
				config = newConfig.Clone();
				if (config.TrailingDrawdown < 1m)	config.TrailingDrawdown = 1m;
				if (config.DailyLossLimit < 0m)		config.DailyLossLimit = 0m;
				if (config.ProfitTarget < 0m)		config.ProfitTarget = 0m;
				if (config.RegularityCapPct < 0m)	config.RegularityCapPct = 0m;
				if (config.MaxTotalContracts < 1)	config.MaxTotalContracts = 1;
			}
		}

		public PureAccountRiskSnapshot GetLastSnapshot()
		{
			lock (sync)
				return lastSnapshot;
		}

		public PureAccountRiskSnapshot Evaluate(decimal netLiquidation, decimal realizedPnl, decimal unrealizedPnl,
												int openContracts, DateTime now, PureSessionCalendar calendar = null)
		{
			PureSessionCalendar cal = calendar ?? PureSessionCalendar.Shared;
			PureSessionInfo sess = cal.GetInfo(now);
			string todayKey = sess.TradingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

			lock (sync)
			{
				decimal effectiveEquity = config.TrailingMode == PureTrailingDdMode.Intraday
					? netLiquidation
					: (netLiquidation - unrealizedPnl);

				if (!initialized)
				{
					initialized		= true;
					peakEquity		= effectiveEquity;
					dayStartEquity	= netLiquidation - realizedPnl - unrealizedPnl;
					sessionDateKey	= todayKey;
				}
				else if (!string.Equals(sessionDateKey, todayKey, StringComparison.Ordinal))
				{
					// Cambio de sesion CME (18:00 ET): rearma cerrojos diarios; mantiene cerrojos permanentes y pico.
					if (config.TrailingMode == PureTrailingDdMode.EndOfDay && effectiveEquity > peakEquity)
						peakEquity = effectiveEquity;
					sessionDateKey	= todayKey;
					dayStartEquity	= netLiquidation - realizedPnl - unrealizedPnl;
					dayLocked		= false;
					if (!permanentLocked)
					{
						lockKind	= PureRiskBreachKind.None;
						lockReason	= null;
					}
				}

				if (config.TrailingMode == PureTrailingDdMode.Intraday && effectiveEquity > peakEquity)
					peakEquity = effectiveEquity;
				else if (config.TrailingMode == PureTrailingDdMode.EndOfDay && (netLiquidation - unrealizedPnl) > peakEquity && openContracts == 0)
					peakEquity = netLiquidation - unrealizedPnl;

				decimal dayPnl				= realizedPnl + unrealizedPnl;
				decimal ddUsed				= Math.Max(0m, peakEquity - netLiquidation);
				decimal trailingRemaining	= config.TrailingDrawdown - ddUsed;
				decimal dailyRemaining		= config.DailyLossLimit > 0m ? config.DailyLossLimit + Math.Min(0m, dayPnl) : decimal.MaxValue;
				decimal regularityPct		= config.ProfitTarget > 0m
												? Math.Round(Math.Max(0m, dayPnl) * 100m / config.ProfitTarget, 2)
												: 0m;

				bool shouldFlatten = false;

				if (!permanentLocked && trailingRemaining <= 0m)
				{
					permanentLocked	= true;
					lockKind		= PureRiskBreachKind.TrailingDrawdown;
					lockReason		= string.Format(CultureInfo.InvariantCulture, "Trailing DD agotado (pico {0:0.00}, equity {1:0.00})", peakEquity, netLiquidation);
				}

				if (!dayLocked && config.DailyLossLimit > 0m && dailyRemaining <= 0m)
				{
					dayLocked = true;
					if (!permanentLocked)
					{
						lockKind	= PureRiskBreachKind.DailyLossLimit;
						lockReason	= string.Format(CultureInfo.InvariantCulture, "Limite diario alcanzado (PnL dia {0:0.00})", dayPnl);
					}
				}

				if (!dayLocked && config.ProfitTarget > 0m && config.RegularityCapPct > 0m && regularityPct >= config.RegularityCapPct)
				{
					dayLocked = true;
					if (!permanentLocked)
					{
						lockKind	= PureRiskBreachKind.RegularityCap;
						lockReason	= string.Format(CultureInfo.InvariantCulture, "Tope regularidad alcanzado ({0:0.0}% >= {1:0.0}%)", regularityPct, config.RegularityCapPct);
					}
				}

				bool contractBreach = openContracts > config.MaxTotalContracts;
				if (contractBreach && !dayLocked && !permanentLocked)
				{
					dayLocked	= true;
					lockKind	= PureRiskBreachKind.MaxContracts;
					lockReason	= string.Format(CultureInfo.InvariantCulture, "Contratos abiertos ({0}) > maximo ({1})", openContracts, config.MaxTotalContracts);
				}

				bool newsBreach = config.EnforceNewsBlackout && sess.InBlackout && openContracts > 0;
				bool locked = permanentLocked || dayLocked;

				if (config.Armed && openContracts > 0 && (locked || newsBreach))
					shouldFlatten = true;

				lastSnapshot = new PureAccountRiskSnapshot
				{
					AccountName			= config.AccountName,
					Armed				= config.Armed,
					IsLocked			= locked,
					IsPermanentLock		= permanentLocked,
					LockKind			= locked ? lockKind : (newsBreach ? PureRiskBreachKind.NewsBlackout : PureRiskBreachKind.None),
					LockReason			= locked ? lockReason : (newsBreach ? "Blackout macro: " + sess.ActiveBlackout.Title : null),
					NetLiquidation		= Math.Round(netLiquidation, 2),
					RealizedPnl			= Math.Round(realizedPnl, 2),
					UnrealizedPnl		= Math.Round(unrealizedPnl, 2),
					PeakEquity			= Math.Round(peakEquity, 2),
					DayPnl				= Math.Round(dayPnl, 2),
					TrailingDdRemaining	= Math.Round(trailingRemaining, 2),
					DailyLossRemaining	= config.DailyLossLimit > 0m ? Math.Round(dailyRemaining, 2) : 0m,
					RegularityPct		= regularityPct,
					OpenContracts		= openContracts,
					MaxContracts		= config.MaxTotalContracts,
					InNewsBlackout		= sess.InBlackout,
					BlackoutTitle		= sess.InBlackout ? sess.ActiveBlackout.Title : null,
					ShouldFlatten		= shouldFlatten
				};

				return lastSnapshot;
			}
		}

		public void TriggerManualLock(string reason)
		{
			lock (sync)
			{
				dayLocked	= true;
				lockKind	= PureRiskBreachKind.ManualLock;
				lockReason	= string.IsNullOrWhiteSpace(reason) ? "Bloqueo manual del operador" : reason.Trim();
				lastSnapshot.IsLocked		= true;
				lastSnapshot.LockKind		= lockKind;
				lastSnapshot.LockReason		= lockReason;
				lastSnapshot.ShouldFlatten	= lastSnapshot.OpenContracts > 0;
			}
		}

		public void UnlockAll(decimal currentNetLiquidation, bool resetPeak)
		{
			lock (sync)
			{
				dayLocked		= false;
				permanentLocked	= false;
				lockKind		= PureRiskBreachKind.None;
				lockReason		= null;
				if (resetPeak && currentNetLiquidation > 0m)
				{
					initialized	= true;
					peakEquity	= currentNetLiquidation;
				}
			}
		}

		public bool SaveToFile(string path)
		{
			if (string.IsNullOrEmpty(path))
				return false;

			try
			{
				PureAccountRiskPersistedState state;
				lock (sync)
				{
					state = new PureAccountRiskPersistedState
					{
						AccountName		= config.AccountName,
						Config			= config.Clone(),
						PeakEquity		= peakEquity,
						DayStartEquity	= dayStartEquity,
						SessionDateKey	= sessionDateKey,
						DayLocked		= dayLocked,
						PermanentLocked	= permanentLocked,
						LockKind		= lockKind,
						LockReason		= lockReason
					};
				}

				string dir = Path.GetDirectoryName(path);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);

				string json = JsonConvert.SerializeObject(state, Formatting.Indented);
				string tmp = path + ".tmp";
				File.WriteAllText(tmp, json, Encoding.UTF8);
				if (File.Exists(path))
					File.Replace(tmp, path, path + ".bak", true);
				else
					File.Move(tmp, path);
				return true;
			}
			catch
			{
				return false;
			}
		}

		public bool LoadFromFile(string path)
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
				return false;

			try
			{
				string json = File.ReadAllText(path, Encoding.UTF8);
				PureAccountRiskPersistedState state = JsonConvert.DeserializeObject<PureAccountRiskPersistedState>(json);
				if (state == null)
					return false;

				lock (sync)
				{
					if (state.Config != null)
						config = state.Config.Clone();
					peakEquity		= state.PeakEquity;
					dayStartEquity	= state.DayStartEquity;
					sessionDateKey	= state.SessionDateKey;
					dayLocked		= state.DayLocked;
					permanentLocked	= state.PermanentLocked;
					lockKind		= state.LockKind;
					lockReason		= state.LockReason;
					initialized		= peakEquity > 0m || !string.IsNullOrEmpty(sessionDateKey);
				}
				return true;
			}
			catch
			{
				return false;
			}
		}
	}
}
