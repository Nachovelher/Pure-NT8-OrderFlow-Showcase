//
// PureCsvWriter - Escritura de CSV en segundo plano, por lotes y resiliente a OneDrive
//
// Las herramientas Pure que exportan datos (marcador de senales, PureL1Flow, diario)
// nunca deben escribir a disco desde el hilo de datos: abrir y cerrar el fichero linea
// por linea provoca bloqueos con OneDrive y congelaria el feed. Aqui las lineas entran en
// una cola acotada y un unico trabajador en segundo plano agrupa todas las pendientes en
// una sola apertura de fichero, con reintentos breves ante IOException por sincronizacion.
//
// Numeros con cultura invariante (punto decimal) y coma como separador.
//
// Instalacion: Documents/NinjaTrader 8/bin/Custom/AddOns/ y F5.
//
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NinjaTrader.NinjaScript.AddOns
{
	public class PureCsvWriter : IDisposable
	{
		private const int DefaultMaxQueueLines	= 10000;
		private const int MaxBatchLines			= 512;
		private const int RetryAttempts			= 3;
		private const int RetryDelayMs			= 40;

		private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

		// Un cerrojo por ruta: dos instancias con el mismo fichero (dos charts iguales) no
		// duplican la cabecera ni chocan al abrirlo a la vez.
		private static readonly ConcurrentDictionary<string, object> pathLocks =
			new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

		private readonly string						filePath;
		private readonly string						header;
		private readonly object						fileSync;
		private readonly int						maxQueueLines;
		private readonly ConcurrentQueue<string>	queue			= new ConcurrentQueue<string>();
		private readonly object						drainSync		= new object();
		private Task								activeDrain		= Task.FromResult(0);
		private int									queuedCount;
		private int									drainScheduled;
		private bool								headerChecked;
		private long								droppedLines;
		private long								errorCount;
		private volatile bool						disposed;

		public volatile string LastError;

		public PureCsvWriter(string filePath, string header, int maxQueueLines = DefaultMaxQueueLines)
		{
			this.filePath		= filePath;
			this.header			= header;
			this.maxQueueLines	= Math.Max(64, maxQueueLines);
			fileSync			= pathLocks.GetOrAdd(filePath ?? string.Empty, _ => new object());
		}

		public string	FilePath		=> filePath;
		public long		DroppedLines	=> Interlocked.Read(ref droppedLines);
		public long		ErrorCount		=> Interlocked.Read(ref errorCount);
		public int		PendingLines	=> Volatile.Read(ref queuedCount);

		public void ClearError()
		{
			LastError = null;
		}

		public void Append(string line)
		{
			if (disposed || line == null)
				return;

			if (Interlocked.Increment(ref queuedCount) > maxQueueLines)
			{
				Interlocked.Decrement(ref queuedCount);
				Interlocked.Increment(ref droppedLines);
				return;
			}

			queue.Enqueue(line);
			ScheduleDrain();
		}

		private void ScheduleDrain()
		{
			if (Interlocked.CompareExchange(ref drainScheduled, 1, 0) != 0)
				return;

			lock (drainSync)
			{
				activeDrain = Task.Factory.StartNew(DrainLoop, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
			}
		}

		private void DrainLoop()
		{
			StringBuilder batch = new StringBuilder(4096);
			try
			{
				while (true)
				{
					batch.Clear();
					int taken = 0;
					while (taken < MaxBatchLines && queue.TryDequeue(out string line))
					{
						Interlocked.Decrement(ref queuedCount);
						batch.Append(line).Append(Environment.NewLine);
						taken++;
					}

					if (taken > 0)
					{
						WriteBatch(batch.ToString());
						continue;
					}

					// Soltar el testigo y comprobar una vez mas por si entro algo justo antes.
					Interlocked.Exchange(ref drainScheduled, 0);
					if (queue.IsEmpty)
						return;

					if (Interlocked.CompareExchange(ref drainScheduled, 1, 0) != 0)
						return;
				}
			}
			catch (Exception ex)
			{
				RecordError(ex.Message);
				Interlocked.Exchange(ref drainScheduled, 0);
			}
		}

		// Espera a que se escriba lo encolado (tests y cierre ordenado). False si vence el plazo.
		public bool Flush(int timeoutMs)
		{
			if (timeoutMs < 0)
				timeoutMs = 0;

			DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
			while (true)
			{
				Task pending;
				lock (drainSync)
					pending = activeDrain;

				int remaining = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
				if (remaining <= 0)
					return queue.IsEmpty && Volatile.Read(ref drainScheduled) == 0;

				try
				{
					if (!pending.Wait(remaining))
						return false;
				}
				catch
				{
					return false;
				}

				if (queue.IsEmpty && Volatile.Read(ref drainScheduled) == 0)
					return true;

				ScheduleDrain();
			}
		}

		private void WriteBatch(string payload)
		{
			for (int attempt = 0; attempt < RetryAttempts; attempt++)
			{
				try
				{
					lock (fileSync)
					{
						if (!headerChecked)
						{
							string dir = Path.GetDirectoryName(filePath);
							if (!string.IsNullOrEmpty(dir))
								Directory.CreateDirectory(dir);
							bool writeHeader = !File.Exists(filePath) || new FileInfo(filePath).Length == 0;
							if (writeHeader && !string.IsNullOrEmpty(header))
								File.AppendAllText(filePath, header + Environment.NewLine, Encoding.UTF8);
							headerChecked = true;
						}
						File.AppendAllText(filePath, payload, Encoding.UTF8);
					}
					return;
				}
				catch (IOException ex)
				{
					if (attempt + 1 < RetryAttempts)
					{
						Thread.Sleep(RetryDelayMs * (attempt + 1));
						continue;
					}
					RecordError(ex.Message);
				}
				catch (Exception ex)
				{
					RecordError(ex.Message);
					return;
				}
			}
		}

		private void RecordError(string message)
		{
			Interlocked.Increment(ref errorCount);
			if (LastError == null)
				LastError = message;
		}

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;
			Flush(2000);
		}

		public static string Num(double v)
		{
			return double.IsNaN(v) || double.IsInfinity(v) ? string.Empty : v.ToString("0.######", CultureInfo.InvariantCulture);
		}

		public static string Stamp(DateTime t)
		{
			return t.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
		}

		// Escapa campos de texto para CSV RFC 4180 si contienen coma, comillas o salto de linea.
		public static string CsvEscape(string s)
		{
			if (string.IsNullOrEmpty(s))
				return string.Empty;

			bool needsQuotes = false;
			for (int i = 0; i < s.Length; i++)
			{
				char c = s[i];
				if (c == ',' || c == '"' || c == '\r' || c == '\n')
				{
					needsQuotes = true;
					break;
				}
			}

			if (!needsQuotes)
				return s;

			return "\"" + s.Replace("\"", "\"\"") + "\"";
		}

		// Nombre de fichero valido ("MNQ 12-26" -> "MNQ_12-26").
		public static string SafeName(string s)
		{
			if (string.IsNullOrEmpty(s))
				return "sin_nombre";

			StringBuilder sb = new StringBuilder(s.Length);
			for (int i = 0; i < s.Length; i++)
			{
				char c = s[i];
				sb.Append(c == ' ' || Array.IndexOf(InvalidFileNameChars, c) >= 0 ? '_' : c);
			}
			return sb.ToString();
		}
	}
}
