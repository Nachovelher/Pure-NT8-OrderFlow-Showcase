//
// PureSessionCalendar - Calendario centralizado de sesiones futures (ET con DST) y blackouts macro
//
// Resuelve el problema de horarios dispersos en indicadores Pure* y estrategias Cand*:
//   - Conversion automatica a hora de Nueva York (Eastern Standard Time, con DST nativo).
//   - Clasificacion de fase de sesion (Asia ETH, London ETH, PreMarket, OpeningDrive,
//     InitialBalance, Midday, Afternoon, MOC, PostClose, Closed / mantenimiento CME).
//   - Fecha de trading CME (rollover a las 18:00 ET del dia previo y salto de fin de semana).
//   - Ventanas de blackout de noticias macro (CPI, FOMC, NFP...) cargadas desde CSV local
//     fuera de OneDrive (%LocalAppData%\NinjaTrader 8\PureConfig\news_calendar.csv).
//
// C# puro sin dependencias de NinjaTrader: 100% testeable fuera de NT8.
// Instalacion: Documents\NinjaTrader 8\bin\Custom\AddOns\ y F5.
//
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace NinjaTrader.NinjaScript.AddOns
{
	public enum PureSessionPhase
	{
		Closed,
		AsiaEth,
		LondonEth,
		PreMarket,
		OpeningDrive,
		InitialBalance,
		Midday,
		Afternoon,
		MocWindow,
		PostClose
	}

	public enum PureNewsImpact
	{
		Low		= 1,
		Medium	= 2,
		High	= 3
	}

	public struct PureNewsEvent
	{
		public DateTime			EventTimeEt;
		public PureNewsImpact	Impact;
		public string			Title;
		public int				BeforeMinutes;
		public int				AfterMinutes;

		public DateTime WindowStartEt => EventTimeEt.AddMinutes(-Math.Max(0, BeforeMinutes));
		public DateTime WindowEndEt   => EventTimeEt.AddMinutes(Math.Max(0, AfterMinutes));
	}

	public struct PureSessionInfo
	{
		public DateTime			TimeEt;
		public DateTime			TradingDate;
		public PureSessionPhase	Phase;
		public bool				IsMarketOpen;
		public bool				IsRth;
		public bool				IsInitialBalance;
		public bool				IsMocWindow;
		public double			MinutesSinceRthOpen;
		public double			MinutesUntilRthClose;
		public bool				InBlackout;
		public PureNewsEvent	ActiveBlackout;
	}

	public class PureSessionCalendar
	{
		private static readonly TimeZoneInfo EasternTz = ResolveEasternTimeZone();

		private static readonly Lazy<PureSessionCalendar> sharedInstance = new Lazy<PureSessionCalendar>(() =>
		{
			PureSessionCalendar cal = new PureSessionCalendar();
			string path = DefaultNewsCalendarPath();
			if (File.Exists(path))
				cal.LoadNewsCsv(path);
			return cal;
		});

		public static PureSessionCalendar Shared => sharedInstance.Value;

		private readonly object					sync	= new object();
		private readonly List<PureNewsEvent>	events	= new List<PureNewsEvent>();

		public int EventCount
		{
			get { lock (sync) return events.Count; }
		}

		private static TimeZoneInfo ResolveEasternTimeZone()
		{
			try { return TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time"); }
			catch
			{
				try { return TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); }
				catch { return TimeZoneInfo.Utc; }
			}
		}

		public static string DefaultNewsCalendarPath()
		{
			string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
			if (!string.IsNullOrEmpty(localApp))
				return Path.Combine(localApp, "NinjaTrader 8", "PureConfig", "news_calendar.csv");
			return "news_calendar.csv";
		}

		// Crea una plantilla CSV de ejemplo si el fichero no existe aun.
		public static bool EnsureSampleCalendarFile(string path = null)
		{
			string target = string.IsNullOrEmpty(path) ? DefaultNewsCalendarPath() : path;
			try
			{
				if (File.Exists(target))
					return true;
				string dir = Path.GetDirectoryName(target);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);
				StringBuilder sb = new StringBuilder();
				sb.AppendLine("# Formato: timestamp_et,impact(Low|Medium|High),title,before_min,after_min");
				sb.AppendLine("# Ejemplo: 2026-12-04 08:30,High,US Non-Farm Payrolls,10,15");
				sb.AppendLine("timestamp_et,impact,title,before_min,after_min");
				File.WriteAllText(target, sb.ToString(), Encoding.UTF8);
				return true;
			}
			catch
			{
				return false;
			}
		}

		public static DateTime ToEastern(DateTime time, bool alreadyEastern = false)
		{
			if (alreadyEastern)
				return DateTime.SpecifyKind(time, DateTimeKind.Unspecified);

			if (time.Kind == DateTimeKind.Utc)
				return TimeZoneInfo.ConvertTimeFromUtc(time, EasternTz);

			return TimeZoneInfo.ConvertTime(time, TimeZoneInfo.Local, EasternTz);
		}

		// Fecha de sesion CME (rollover a las 18:00 ET).
		public static DateTime GetTradingDateFromEt(DateTime et)
		{
			DayOfWeek dow = et.DayOfWeek;
			int mins = et.Hour * 60 + et.Minute;

			if (dow == DayOfWeek.Saturday)
				return et.Date.AddDays(2);
			if (dow == DayOfWeek.Sunday)
				return et.Date.AddDays(1);
			if (dow == DayOfWeek.Friday && mins >= 17 * 60)
				return et.Date.AddDays(3);

			return mins >= 18 * 60 ? et.Date.AddDays(1) : et.Date;
		}

		public static PureSessionPhase ClassifyPhaseEt(DateTime et)
		{
			DayOfWeek dow = et.DayOfWeek;
			int mins = et.Hour * 60 + et.Minute;

			// Fin de semana CME: viernes 17:00 ET hasta domingo 18:00 ET
			if (dow == DayOfWeek.Saturday)
				return PureSessionPhase.Closed;
			if (dow == DayOfWeek.Friday && mins >= 17 * 60)
				return PureSessionPhase.Closed;
			if (dow == DayOfWeek.Sunday && mins < 18 * 60)
				return PureSessionPhase.Closed;

			// Mantenimiento diario CME: 17:00 - 18:00 ET
			if (mins >= 17 * 60 && mins < 18 * 60)
				return PureSessionPhase.Closed;

			if (mins >= 18 * 60 || mins < 3 * 60)
				return PureSessionPhase.AsiaEth;
			if (mins < 8 * 60)
				return PureSessionPhase.LondonEth;
			if (mins < 9 * 60 + 30)
				return PureSessionPhase.PreMarket;
			if (mins < 10 * 60)
				return PureSessionPhase.OpeningDrive;
			if (mins < 10 * 60 + 30)
				return PureSessionPhase.InitialBalance;
			if (mins < 14 * 60)
				return PureSessionPhase.Midday;
			if (mins < 15 * 60 + 45)
				return PureSessionPhase.Afternoon;
			if (mins < 16 * 60)
				return PureSessionPhase.MocWindow;

			return PureSessionPhase.PostClose;
		}

		public PureSessionInfo GetInfo(DateTime time, bool alreadyEastern = false, PureNewsImpact minBlackoutImpact = PureNewsImpact.High)
		{
			DateTime et = ToEastern(time, alreadyEastern);
			PureSessionPhase phase = ClassifyPhaseEt(et);
			double minsOfDay = et.Hour * 60.0 + et.Minute + et.Second / 60.0;

			bool isRth = phase == PureSessionPhase.OpeningDrive
				|| phase == PureSessionPhase.InitialBalance
				|| phase == PureSessionPhase.Midday
				|| phase == PureSessionPhase.Afternoon
				|| phase == PureSessionPhase.MocWindow;

			bool inBlackout = IsInBlackoutEt(et, out PureNewsEvent active, minBlackoutImpact);

			return new PureSessionInfo
			{
				TimeEt					= et,
				TradingDate				= GetTradingDateFromEt(et),
				Phase					= phase,
				IsMarketOpen			= phase != PureSessionPhase.Closed,
				IsRth					= isRth,
				IsInitialBalance		= phase == PureSessionPhase.OpeningDrive || phase == PureSessionPhase.InitialBalance,
				IsMocWindow				= phase == PureSessionPhase.MocWindow,
				MinutesSinceRthOpen		= minsOfDay - (9 * 60 + 30),
				MinutesUntilRthClose	= (16 * 60) - minsOfDay,
				InBlackout				= inBlackout,
				ActiveBlackout			= active
			};
		}

		public void ClearBlackouts()
		{
			lock (sync)
				events.Clear();
		}

		public void AddBlackout(DateTime eventTimeEt, string title, PureNewsImpact impact = PureNewsImpact.High, int beforeMinutes = 5, int afterMinutes = 10)
		{
			PureNewsEvent ev = new PureNewsEvent
			{
				EventTimeEt		= DateTime.SpecifyKind(eventTimeEt, DateTimeKind.Unspecified),
				Title			= string.IsNullOrWhiteSpace(title) ? "Macro Event" : title.Trim(),
				Impact			= impact,
				BeforeMinutes	= Math.Max(0, beforeMinutes),
				AfterMinutes	= Math.Max(0, afterMinutes)
			};

			lock (sync)
			{
				events.Add(ev);
				events.Sort((a, b) => a.EventTimeEt.CompareTo(b.EventTimeEt));
			}
		}

		public int LoadNewsCsv(string path)
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
				return 0;

			List<PureNewsEvent> loaded = new List<PureNewsEvent>();
			CultureInfo ci = CultureInfo.InvariantCulture;
			string[] formats = { "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" };

			try
			{
				string[] lines = File.ReadAllLines(path, Encoding.UTF8);
				for (int i = 0; i < lines.Length; i++)
				{
					string raw = lines[i];
					if (string.IsNullOrWhiteSpace(raw))
						continue;
					string trimmed = raw.Trim();
					if (trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase))
						continue;

					string[] parts = trimmed.Split(',');
					if (parts.Length < 3)
						continue;

					DateTime dt;
					if (!DateTime.TryParseExact(parts[0].Trim(), formats, ci, DateTimeStyles.None, out dt) &&
						!DateTime.TryParse(parts[0].Trim(), ci, DateTimeStyles.None, out dt))
						continue;

					PureNewsImpact impact = PureNewsImpact.High;
					if (Enum.TryParse(parts[1].Trim(), true, out PureNewsImpact parsedImpact))
						impact = parsedImpact;

					string title = parts[2].Trim();
					int before = 5;
					int after = 10;
					if (parts.Length >= 4) int.TryParse(parts[3].Trim(), NumberStyles.Integer, ci, out before);
					if (parts.Length >= 5) int.TryParse(parts[4].Trim(), NumberStyles.Integer, ci, out after);

					loaded.Add(new PureNewsEvent
					{
						EventTimeEt		= DateTime.SpecifyKind(dt, DateTimeKind.Unspecified),
						Impact			= impact,
						Title			= string.IsNullOrEmpty(title) ? "Macro Event" : title,
						BeforeMinutes	= Math.Max(0, before),
						AfterMinutes	= Math.Max(0, after)
					});
				}
			}
			catch
			{
				return 0;
			}

			loaded.Sort((a, b) => a.EventTimeEt.CompareTo(b.EventTimeEt));
			lock (sync)
			{
				events.Clear();
				events.AddRange(loaded);
			}
			return loaded.Count;
		}

		public bool IsInBlackout(DateTime time, out PureNewsEvent activeEvent, PureNewsImpact minImpact = PureNewsImpact.High, bool alreadyEastern = false)
		{
			return IsInBlackoutEt(ToEastern(time, alreadyEastern), out activeEvent, minImpact);
		}

		private bool IsInBlackoutEt(DateTime et, out PureNewsEvent activeEvent, PureNewsImpact minImpact)
		{
			activeEvent = default;
			lock (sync)
			{
				for (int i = 0; i < events.Count; i++)
				{
					PureNewsEvent ev = events[i];
					if (ev.Impact < minImpact)
						continue;
					if (et >= ev.WindowStartEt && et <= ev.WindowEndEt)
					{
						activeEvent = ev;
						return true;
					}
				}
			}
			return false;
		}

		public bool TryGetNextBlackout(DateTime time, out PureNewsEvent nextEvent, out TimeSpan until, PureNewsImpact minImpact = PureNewsImpact.High, bool alreadyEastern = false)
		{
			DateTime et = ToEastern(time, alreadyEastern);
			nextEvent = default;
			until = TimeSpan.Zero;

			lock (sync)
			{
				for (int i = 0; i < events.Count; i++)
				{
					PureNewsEvent ev = events[i];
					if (ev.Impact < minImpact)
						continue;
					if (ev.WindowEndEt >= et)
					{
						nextEvent = ev;
						until = ev.WindowStartEt > et ? ev.WindowStartEt - et : TimeSpan.Zero;
						return true;
					}
				}
			}
			return false;
		}

		public static string PhaseLabel(PureSessionPhase phase)
		{
			switch (phase)
			{
				case PureSessionPhase.Closed:			return "Cerrado / Mantenimiento";
				case PureSessionPhase.AsiaEth:			return "Asia ETH";
				case PureSessionPhase.LondonEth:		return "Londres ETH";
				case PureSessionPhase.PreMarket:		return "Pre-Market NY";
				case PureSessionPhase.OpeningDrive:		return "Opening Drive (09:30-10:00)";
				case PureSessionPhase.InitialBalance:	return "Initial Balance (10:00-10:30)";
				case PureSessionPhase.Midday:			return "Midday (10:30-14:00)";
				case PureSessionPhase.Afternoon:		return "Afternoon (14:00-15:45)";
				case PureSessionPhase.MocWindow:		return "MOC Window (15:45-16:00)";
				case PureSessionPhase.PostClose:		return "Post-Close (16:00-17:00)";
				default:								return phase.ToString();
			}
		}
	}
}
