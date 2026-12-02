//
// PureSignalHub - Bus de senales compartido entre los scripts Pure*
//
// Todos los .cs de bin\Custom compilan en NinjaTrader.Custom.dll, asi que esta clase
// estatica es visible desde indicadores, columnas SuperDOM, estrategias y AddOns a la vez.
// Los productores publican senales en sus puntos de disparo; los consumidores
// (PureAlertEngine, PureConfluence, PureSignalScorecard, PureHubStrategy,
// PureCommandCenterAddOn) las leen sin interferirse.
//
// Mejoras clave:
//   - Aislamiento de excepciones por suscriptor en Published (un fallo no tumba el feed).
//   - Identidad opcional de Producer para distinguir indicadores que comparten fuente.
//   - Marca PublishedUtc uniforme (independiente de si el productor usa hora de feed o PC).
//   - Diccionarios anidados por instrumento (cero concatenaciones de string en hot-path).
//   - ReleaseEngine atomico.
//
// Instalacion: Documents\NinjaTrader 8\bin\Custom\AddOns\ y F5.
//
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace NinjaTrader.NinjaScript.AddOns
{
	public enum PureSignalSource
	{
		TapeBurst,
		Sweep,
		Imbalance,
		Absorption,
		EffortResult,
		Retest,
		Vacuum,
		Regime,
		Confluence,
		DeltaDivergence,
		Breadth,
		BreadthDivergence,
		Microstructure,		// PureL1Flow: OFI + desequilibrio de cola del mejor nivel
		// Anadidos al final para preservar valores numericos existentes:
		Iceberg,
		Stacking,
		Pulling,
		OrderFlowPattern,
		SessionEvent,
		RiskAlert
	}

	public struct PureSignal
	{
		public string			Instrument;
		public PureSignalSource	Source;
		public int				Direction;		// -1 bajista, 0 estado, +1 alcista
		public double			Strength;		// 0..1
		public double			Price;
		public DateTime			Time;			// hora declarada por el productor
		public string			Producer;		// opcional: nombre del indicador/motor emisor
		public DateTime			PublishedUtc;	// reloj UTC uniforme al entrar al bus
	}

	public static class PureSignalHub
	{
		private const int MaxQueue = 512;

		// Cada senal publicada como evento (solo las que entran en cola). Ver Publish.
		public static event Action<PureSignal> Published;

		// Estado mas reciente por instrumento -> fuente (O(1), sin concatenar strings).
		private static readonly ConcurrentDictionary<string, ConcurrentDictionary<PureSignalSource, PureSignal>> latestBySource =
			new ConcurrentDictionary<string, ConcurrentDictionary<PureSignalSource, PureSignal>>(StringComparer.Ordinal);

		// Estado mas reciente por instrumento -> "fuente|productor" (evita colisiones entre productores).
		private static readonly ConcurrentDictionary<string, ConcurrentDictionary<string, PureSignal>> latestByProducer =
			new ConcurrentDictionary<string, ConcurrentDictionary<string, PureSignal>>(StringComparer.Ordinal);

		// Cola de eventos por instrumento, para el motor de alertas.
		private static readonly ConcurrentDictionary<string, ConcurrentQueue<PureSignal>> queues =
			new ConcurrentDictionary<string, ConcurrentQueue<PureSignal>>(StringComparer.Ordinal);

		// Guard contra motores duplicados: primer engine que reclama un instrumento gana.
		private static readonly ConcurrentDictionary<string, int> engineClaims =
			new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

		private static long totalPublished;
		private static long subscriberErrorCount;
		private static volatile string lastSubscriberError;

		public static long		TotalPublished			=> Interlocked.Read(ref totalPublished);
		public static long		SubscriberErrorCount	=> Interlocked.Read(ref subscriberErrorCount);
		public static string	LastSubscriberError		=> lastSubscriberError;

		// Firma historica retrocompatible (producer = null).
		public static void Publish(string instrument, PureSignalSource source, int direction, double strength, double price, DateTime time, bool enqueue = true)
		{
			Publish(instrument, source, direction, strength, price, time, enqueue, null);
		}

		// enqueue=false actualiza solo el estado (para refrescos periodicos que no deben
		// generar una alerta nueva, p.ej. el estado del vacio de liquidez).
		public static void Publish(string instrument, PureSignalSource source, int direction, double strength, double price, DateTime time, bool enqueue, string producer)
		{
			if (string.IsNullOrEmpty(instrument))
				return;

			PureSignal s = new PureSignal
			{
				Instrument		= instrument,
				Source			= source,
				Direction		= direction > 0 ? 1 : direction < 0 ? -1 : 0,
				Strength		= double.IsNaN(strength) ? 0.0 : Math.Max(0.0, Math.Min(1.0, strength)),
				Price			= price,
				Time			= time,
				Producer		= string.IsNullOrWhiteSpace(producer) ? null : producer.Trim(),
				PublishedUtc	= DateTime.UtcNow
			};

			PublishSignal(s, enqueue);
		}

		public static void PublishSignal(PureSignal s, bool enqueue = true)
		{
			if (string.IsNullOrEmpty(s.Instrument))
				return;

			if (s.PublishedUtc == default)
				s.PublishedUtc = DateTime.UtcNow;

			ConcurrentDictionary<PureSignalSource, PureSignal> srcMap =
				latestBySource.GetOrAdd(s.Instrument, _ => new ConcurrentDictionary<PureSignalSource, PureSignal>());
			srcMap[s.Source] = s;

			string prodKey = s.Producer != null ? ((int)s.Source).ToString() + "|" + s.Producer : ((int)s.Source).ToString();
			ConcurrentDictionary<string, PureSignal> prodMap =
				latestByProducer.GetOrAdd(s.Instrument, _ => new ConcurrentDictionary<string, PureSignal>(StringComparer.Ordinal));
			prodMap[prodKey] = s;

			Interlocked.Increment(ref totalPublished);

			if (!enqueue)
				return;

			// Invocacion aislada por suscriptor: un error en un chart/estrategia nunca bloquea
			// ni tumba a los demas suscriptores ni al hilo de datos del productor.
			Action<PureSignal> observers = Published;
			if (observers != null)
			{
				Delegate[] handlers = observers.GetInvocationList();
				for (int i = 0; i < handlers.Length; i++)
				{
					try
					{
						((Action<PureSignal>)handlers[i])(s);
					}
					catch (Exception ex)
					{
						Interlocked.Increment(ref subscriberErrorCount);
						lastSubscriberError = ex.GetType().Name + ": " + ex.Message;
					}
				}
			}

			ConcurrentQueue<PureSignal> q = queues.GetOrAdd(s.Instrument, _ => new ConcurrentQueue<PureSignal>());
			q.Enqueue(s);
			while (q.Count > MaxQueue && q.TryDequeue(out _)) { }
		}

		public static bool TryDequeue(string instrument, out PureSignal signal)
		{
			signal = default;
			return !string.IsNullOrEmpty(instrument) &&
				   queues.TryGetValue(instrument, out ConcurrentQueue<PureSignal> q) &&
				   q.TryDequeue(out signal);
		}

		public static bool TryGetLatest(string instrument, PureSignalSource source, out PureSignal signal)
		{
			signal = default;
			return !string.IsNullOrEmpty(instrument) &&
				   latestBySource.TryGetValue(instrument, out ConcurrentDictionary<PureSignalSource, PureSignal> map) &&
				   map.TryGetValue(source, out signal);
		}

		public static bool TryGetLatest(string instrument, PureSignalSource source, string producer, out PureSignal signal)
		{
			if (string.IsNullOrWhiteSpace(producer))
				return TryGetLatest(instrument, source, out signal);

			signal = default;
			if (string.IsNullOrEmpty(instrument))
				return false;

			string prodKey = ((int)source).ToString() + "|" + producer.Trim();
			return latestByProducer.TryGetValue(instrument, out ConcurrentDictionary<string, PureSignal> map) &&
				   map.TryGetValue(prodKey, out signal);
		}

		public static List<PureSignal> GetLatest(string instrument)
		{
			List<PureSignal> result = new List<PureSignal>();
			if (string.IsNullOrEmpty(instrument))
				return result;

			if (latestBySource.TryGetValue(instrument, out ConcurrentDictionary<PureSignalSource, PureSignal> map))
			{
				foreach (KeyValuePair<PureSignalSource, PureSignal> kvp in map)
					result.Add(kvp.Value);
			}
			return result;
		}

		// Devuelve la foto mas reciente desglosada por (Source, Producer) sin sobrescrituras.
		public static List<PureSignal> GetLatestByProducer(string instrument)
		{
			List<PureSignal> result = new List<PureSignal>();
			if (string.IsNullOrEmpty(instrument))
				return result;

			if (latestByProducer.TryGetValue(instrument, out ConcurrentDictionary<string, PureSignal> map))
			{
				foreach (KeyValuePair<string, PureSignal> kvp in map)
					result.Add(kvp.Value);
			}
			return result;
		}

		public static List<string> GetActiveInstruments()
		{
			List<string> list = new List<string>(latestBySource.Keys);
			list.Sort(StringComparer.Ordinal);
			return list;
		}

		public static void ClearInstrument(string instrument)
		{
			if (string.IsNullOrEmpty(instrument))
				return;

			latestBySource.TryRemove(instrument, out _);
			latestByProducer.TryRemove(instrument, out _);
			queues.TryRemove(instrument, out _);
		}

		public static void ResetAll()
		{
			latestBySource.Clear();
			latestByProducer.Clear();
			queues.Clear();
			engineClaims.Clear();
			Interlocked.Exchange(ref totalPublished, 0);
			Interlocked.Exchange(ref subscriberErrorCount, 0);
			lastSubscriberError = null;
		}

		// true si este instanceId es (o pasa a ser) el motor de alertas del instrumento.
		public static bool ClaimEngine(string instrument, int instanceId)
		{
			if (string.IsNullOrEmpty(instrument))
				return false;
			return engineClaims.GetOrAdd(instrument, instanceId) == instanceId;
		}

		// Liberacion atomica: solo elimina si el valor actual sigue siendo instanceId.
		public static void ReleaseEngine(string instrument, int instanceId)
		{
			if (string.IsNullOrEmpty(instrument))
				return;
			((ICollection<KeyValuePair<string, int>>)engineClaims).Remove(new KeyValuePair<string, int>(instrument, instanceId));
		}
	}
}
