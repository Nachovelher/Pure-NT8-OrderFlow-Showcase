//
// PureTimeCalibration - Calibracion horaria de umbrales (con varianza y persistencia)
//
// La actividad tipica no es la misma en la apertura que a mediodia: un umbral fijo
// dispara de mas en la apertura y de menos en horas lentas. Esta clase aprende la
// media y dispersion (Welford) de una metrica por bloque de 30 minutos del dia y
// devuelve un factor de escala (bucket / media global) acotado, el valor esperado
// del bloque o el Z-score normalizado por franja horaria.
//
// Soporta guardado/carga opcional a disco (CSV ligero) para conservar el perfil entre
// reinicios de NinjaTrader sin recalibrar desde cero cada sesion.
//
// La usan PureTapeSpeed, PureSweepDetector, PureEffortResult, PureAbsorptionChart y
// PureDeltaTail.
//
// Instalacion: Documents\NinjaTrader 8\bin\Custom\AddOns\ y F5.
//
using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace NinjaTrader.NinjaScript.AddOns
{
	public class PureTimeCalibration
	{
		private const int Buckets		= 48;		// bloques de 30 min
		private const int DefaultMin	= 30;		// muestras minimas para fiarse de un bloque

		private readonly int		minSamples;
		private readonly double[]	avg	= new double[Buckets];
		private readonly double[]	var	= new double[Buckets];	// varianza exponencial/rodante por bloque
		private readonly int[]		cnt	= new int[Buckets];
		private double				globalAvg;
		private int					globalCnt;

		public PureTimeCalibration()
			: this(DefaultMin)
		{
		}

		public PureTimeCalibration(int minSamplesPerBucket)
		{
			minSamples = Math.Max(2, minSamplesPerBucket);
		}

		private static int Bucket(DateTime t) => Math.Max(0, Math.Min(Buckets - 1, (t.Hour * 60 + t.Minute) / 30));

		public int SampleCount(DateTime time) => cnt[Bucket(time)];
		public int GlobalSamples => globalCnt;
		public double GlobalAverage => globalAvg;

		public void Update(DateTime time, double value)
		{
			if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value))
				return;

			int b = Bucket(time);
			cnt[b]++;
			double alpha = 1.0 / Math.Min(cnt[b], 500);
			double diff = value - avg[b];
			avg[b] += alpha * diff;
			// Varianza EWMA/Welford estable: permite z-score horario sin guardar muestras.
			if (cnt[b] > 1)
				var[b] = (1.0 - alpha) * (var[b] + alpha * diff * diff);

			globalCnt++;
			globalAvg += (value - globalAvg) / Math.Min(globalCnt, 5000);
		}

		// Factor de escala del bloque actual respecto a la media global, acotado [0.4, 3].
		// 1 si aun no hay muestra suficiente.
		public double Factor(DateTime time)
		{
			int b = Bucket(time);
			if (cnt[b] < minSamples || globalAvg <= 0)
				return 1;
			return Math.Max(0.4, Math.Min(3.0, avg[b] / globalAvg));
		}

		// Valor esperado de la metrica en el bloque actual; fallback si no hay muestra.
		public double Expected(DateTime time, double fallback)
		{
			int b = Bucket(time);
			return cnt[b] >= minSamples ? avg[b] : fallback;
		}

		// Desviacion tipica estimada del bloque actual; 0 si no hay muestra suficiente.
		public double StdDev(DateTime time)
		{
			int b = Bucket(time);
			return cnt[b] >= minSamples && var[b] > 0 ? Math.Sqrt(var[b]) : 0;
		}

		// Z-score de un valor respecto a la franja horaria actual; 0 si no hay muestra o dispersion.
		public double ZScore(DateTime time, double value)
		{
			double sd = StdDev(time);
			if (sd <= 1e-12)
				return 0;
			return (value - avg[Bucket(time)]) / sd;
		}

		public void Reset()
		{
			Array.Clear(avg, 0, avg.Length);
			Array.Clear(var, 0, var.Length);
			Array.Clear(cnt, 0, cnt.Length);
			globalAvg = 0;
			globalCnt = 0;
		}

		// Persistencia atomica opcional (CSV: bucket,cnt,avg,var). Recomendado guardar fuera de OneDrive.
		public bool Save(string path)
		{
			if (string.IsNullOrEmpty(path))
				return false;

			try
			{
				string dir = Path.GetDirectoryName(path);
				if (!string.IsNullOrEmpty(dir))
					Directory.CreateDirectory(dir);

				CultureInfo ci = CultureInfo.InvariantCulture;
				StringBuilder sb = new StringBuilder(2048);
				sb.AppendLine("bucket,cnt,avg,var");
				sb.AppendFormat(ci, "-1,{0},{1:G17},0", globalCnt, globalAvg).AppendLine();
				for (int i = 0; i < Buckets; i++)
				{
					if (cnt[i] > 0)
						sb.AppendFormat(ci, "{0},{1},{2:G17},{3:G17}", i, cnt[i], avg[i], var[i]).AppendLine();
				}

				string tmp = path + ".tmp";
				File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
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

		public bool Load(string path)
		{
			if (string.IsNullOrEmpty(path) || !File.Exists(path))
				return false;

			try
			{
				CultureInfo ci = CultureInfo.InvariantCulture;
				string[] lines = File.ReadAllLines(path, Encoding.UTF8);
				Reset();
				bool any = false;

				for (int i = 1; i < lines.Length; i++)
				{
					string line = lines[i];
					if (string.IsNullOrWhiteSpace(line))
						continue;
					string[] parts = line.Split(',');
					if (parts.Length < 4)
						continue;

					if (!int.TryParse(parts[0], NumberStyles.Integer, ci, out int b) ||
						!int.TryParse(parts[1], NumberStyles.Integer, ci, out int c) ||
						!double.TryParse(parts[2], NumberStyles.Float, ci, out double a) ||
						!double.TryParse(parts[3], NumberStyles.Float, ci, out double v))
						continue;

					if (b == -1)
					{
						globalCnt = Math.Max(0, c);
						globalAvg = a > 0 ? a : 0;
						any = true;
					}
					else if (b >= 0 && b < Buckets)
					{
						cnt[b] = Math.Max(0, c);
						avg[b] = a > 0 ? a : 0;
						var[b] = v > 0 ? v : 0;
						any = true;
					}
				}
				return any;
			}
			catch
			{
				return false;
			}
		}
	}
}
