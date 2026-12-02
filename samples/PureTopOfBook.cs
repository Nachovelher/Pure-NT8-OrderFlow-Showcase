//
// PureTopOfBook - Microestructura del mejor nivel (pieza compartida, sin NinjaTrader)
//
// Tres medidas del Level 1 (mejor bid y mejor ask con su tamano):
//
//   OFI - Order Flow Imbalance (Cont, Kukanov & Stoikov 2014). Flujo neto en el mejor
//         nivel a partir de los CAMBIOS de cotizacion: tamano que entra en el bid o sale
//         del ask suma; tamano que entra en el ask o sale del bid resta.
//
//   Microprecio (Stoikov 2018). Precio justo ponderado por las colas del mejor nivel:
//         (Qb * Ask + Qa * Bid) / (Qb + Qa).
//
//   Desequilibrio de cola: (Qb - Qa) / (Qb + Qa), de -1 a +1.
//
// Usa comparacion de precios con tolerancia epsilon para evitar falsos picos de OFI por
// ruido de coma flotante y protege contra libros cruzados (Bid > Ask).
// Sin dependencias de NinjaTrader para poder probarlo aislado.
//
// Instalacion: Documents/NinjaTrader 8/bin/Custom/AddOns/ y F5.
//
using System;

namespace NinjaTrader.NinjaScript.AddOns
{
	public class PureTopOfBook
	{
		public double BidPrice	{ get; private set; }
		public double BidSize	{ get; private set; }
		public double AskPrice	{ get; private set; }
		public double AskSize	{ get; private set; }

		private static bool SamePrice(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1.0, Math.Abs(a));

		public bool IsCrossed	=> BidPrice > 0 && AskPrice > 0 && BidPrice > AskPrice && !SamePrice(BidPrice, AskPrice);
		public bool IsLocked	=> BidPrice > 0 && AskPrice > 0 && SamePrice(BidPrice, AskPrice);
		public bool HasQuote	=> BidPrice > 0 && AskPrice > 0 && !IsCrossed && BidSize + AskSize > 0;
		public double Mid		=> HasQuote ? (BidPrice + AskPrice) / 2.0 : 0;
		public double Spread	=> HasQuote ? Math.Max(0.0, AskPrice - BidPrice) : 0;

		// Tamano medio de las dos colas: escala natural para normalizar el OFI.
		public double TopDepth	=> (BidSize + AskSize) / 2.0;

		public double Microprice		=> HasQuote ? (BidSize * AskPrice + AskSize * BidPrice) / (BidSize + AskSize) : 0;
		public double QueueImbalance	=> HasQuote ? (BidSize - AskSize) / (BidSize + AskSize) : 0;

		public double MicropriceDeviationTicks(double tickSize)
		{
			return HasQuote && tickSize > 0 ? (Microprice - Mid) / tickSize : 0;
		}

		public double SpreadTicks(double tickSize)
		{
			return HasQuote && tickSize > 0 ? Spread / tickSize : 0;
		}

		// Aplica la nueva cotizacion de UN lado y devuelve el incremento de OFI en contratos.
		// Cada evento cambia un solo lado, asi que la formula de Cont et al. se reparte:
		//   bid: + tamano nuevo si el precio sube o se mantiene; - tamano viejo si baja o se mantiene
		//   ask: - tamano nuevo si el precio baja o se mantiene; + tamano viejo si sube o se mantiene
		// Mismo precio (dentro de epsilon) = diferencia de tamanos. La primera cotizacion inicializa.
		public double OnQuote(bool isAsk, double price, double size)
		{
			if (price <= 0 || size < 0 || double.IsNaN(price) || double.IsNaN(size))
				return 0;

			double e = 0;
			if (isAsk)
			{
				if (AskPrice > 0)
				{
					bool same = SamePrice(price, AskPrice);
					if (same || price < AskPrice) e -= size;
					if (same || price > AskPrice) e += AskSize;
				}
				AskPrice	= price;
				AskSize		= size;
			}
			else
			{
				if (BidPrice > 0)
				{
					bool same = SamePrice(price, BidPrice);
					if (same || price > BidPrice) e += size;
					if (same || price < BidPrice) e -= BidSize;
				}
				BidPrice	= price;
				BidSize		= size;
			}
			return e;
		}

		public void Reset()
		{
			BidPrice	= 0;
			BidSize		= 0;
			AskPrice	= 0;
			AskSize		= 0;
		}
	}
}
