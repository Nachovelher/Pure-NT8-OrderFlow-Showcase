# ⚡ Pure NT8 Suite — Order Flow, Market Microstructure (L1/L2), Custom BarsTypes & Control Center Ecosystem

[![Platform](https://img.shields.io/badge/platform-NinjaTrader%208.1%2B-orange.svg)](https://ninjatrader.com/)
[![Language](https://img.shields.io/badge/language-C%23%20%2F%20.NET%20%7C%20SharpDX%20%7C%20WPF-239120.svg)](#)
[![Scale](https://img.shields.io/badge/codebase-~23.400%20LOC%20%7C%2069%20active%20modules-informational.svg)](#%EF%B8%8F-arquitectura-del-ecosistema-23400-loc-activos)
[![BarsTypes](https://img.shields.io/badge/BarsTypes-4%20Real%20OHLC%20(910..913)-007ec6.svg)](#4-velas-personalizadas-con-ohlc-100--real-barstypes)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Side Project](https://img.shields.io/badge/project-personal%20side--project-8a2be2.svg)](#)

> [!IMPORTANT]
> **🔒 Nota sobre Propiedad Intelectual y Muestras de Código (*Code Samples*)**
>
> **Pure NT8 Suite** es un ***side-project* personal e independiente de ingeniería de sistemas en tiempo real, microestructura de mercado (L1/L2) y renderizado de baja latencia** desarrollado íntegramente en C# para **NinjaTrader 8** (`8.1.7.2+`).
>
> Por motivos de protección de propiedad intelectual, el repositorio completo con los **69 módulos C# activos (~23.400 LOC activos; ~25.900 LOC incluyendo columnas legacy archivadas): 38 indicadores de gráfico, 20 motores compartidos y AddOns WPF, 6 columnas de SuperDOM consolidadas, 4 tipos de velas personalizadas (`BarsTypes`) y 1 herramienta de dibujo** se mantiene en privado (`Nachovelher/Pure-NT8-Suite`).
>
> Este repositorio público actúa como **escaparate técnico y de arquitectura** e incluye:
> - La documentación completa de arquitectura y el **[Catálogo Técnico de los 69 Módulos Activos (`docs/CATALOGO_INDICADORES.md`)](docs/CATALOGO_INDICADORES.md)**.
> - **9 muestras reales de motores C# de infraestructura y velas en [`samples/`](samples/)** (desacoplados de la lógica propietaria de los indicadores):
>   - [`samples/PureSignalHub.cs`](samples/PureSignalHub.cs) — Bus *pub/sub* estático y *thread-safe* particionado por instrumento, aislamiento de excepciones por suscriptor y diccionarios anidados sin concatenaciones en *hot-path*.
>   - [`samples/PureTopOfBook.cs`](samples/PureTopOfBook.cs) — Implementación en C# puro de **OFI (*Order Flow Imbalance*, Cont, Kukanov & Stoikov 2014)**, **Microprecio (Stoikov 2018)** y *Queue Imbalance* con protección contra libros cruzados y tolerancia *epsilon*.
>   - [`samples/PureDepthBook.cs`](samples/PureDepthBook.cs) — Motor de replicación del libro Nivel 2 indexado por posición (elimina niveles fantasma fuera del top-$N$), pool de `PureDepthRow` para reducir GC y cubetas de antigüedad **anti-spoofing / quote-stuffing**.
>   - [`samples/PureTimeCalibration.cs`](samples/PureTimeCalibration.cs) — Calibrador adaptativo por bloques horarios de 30 minutos con media/varianza de Welford y persistencia CSV entre reinicios.
>   - [`samples/PureCsvWriter.cs`](samples/PureCsvWriter.cs) — Escritor CSV asíncrono con cola acotada, drenaje por lotes, cerrojo por ruta y reintentos frente a bloqueos de OneDrive.
>   - [`samples/PureSessionCalendar.cs`](samples/PureSessionCalendar.cs) — Calendario centralizado de sesiones futuros CME (conversión a NY ET con DST nativo, rollover 18:00 ET y blackouts macro).
>   - [`samples/PureExecutionAnalytics.cs`](samples/PureExecutionAnalytics.cs) — Motor de auditoría de calidad de ejecución (*slippage* real vs. BBO/Mid y *markout* `+1s/+5s/+30s`).
>   - [`samples/PureAccountRiskEngine.cs`](samples/PureAccountRiskEngine.cs) — Motor puro de reglas de riesgo de cuenta (Trailing DD Intraday/EOD persistido atómicamente en JSON, Daily Loss Limit, Regularity Cap y límite global de contratos).
>   - [`samples/PureDollarBarsType.cs`](samples/PureDollarBarsType.cs) — Implementación de *Dollar Bars* (López de Prado, ID `911`) con **OHLC 100 % real** para NinjaTrader 8.
>
> *El repositorio privado completo está disponible para demostración en vivo o revisión técnica durante procesos de selección.*

---

## 🎯 Pilares de Ingeniería y Microestructura

### 1. Bus de Señales Inter-Componentes (`PureSignalHub`) y Ventanas Nativas de Control Center (WPF)
Todos los estudios compilan en `NinjaTrader.Custom.dll` y se comunican en tiempo real a través de un bus *pub/sub* en memoria particionado por instrumento ([`PureSignalHub`](samples/PureSignalHub.cs)), que alimenta tanto a indicadores de gráfico y columnas SuperDOM como a **3 AddOns nativos de Control Center en WPF** (`PureCommandCenterAddOn`, `PurePropRiskGuardAddOn`, `PureSessionJournalAddOn`):

```mermaid
flowchart LR
    subgraph Bars["Velas Personalizadas (BarsTypes · OHLC Real)"]
        BT["PureDeltaImbalance (910)<br/>PureDollar (911) · PureReversal (912)<br/>PureAdaptiveRange (913)"]
    end

    subgraph Productores["Productores (38 Indicadores + 6 SuperDOM)"]
        A["PureBookmap (SharpDX Heatmap L2 + Bubbles)"]
        B["PureOrderFlowPro (1-Tick sin Tick Replay)"]
        C["PureL1Flow · PureAbsorption · PureAuction"]
        D["PureRestingImbalance · PurePullStack · PureSweep"]
        E["PureSmtDivergence · PureNextObstacle · PureRvol"]
    end

    Hub(("PureSignalHub\n(Bus Thread-Safe\npor Instrumento)"))

    subgraph Consumidores["Síntesis, Control Center WPF y Riesgo"]
        I["PureCommandCenterAddOn (WPF)<br/>Confluencia · Scorecard · Feed · Salud"]
        J["PurePropRiskGuardAddOn (WPF)<br/>Trailing DD · Daily Loss · Flatten & Lock"]
        K["PureSessionJournalAddOn (WPF)<br/>Diario Automático + Contexto Hub + Slippage"]
        L["PureDomHud (SuperDOM Unificado)<br/>L1 OFI/Microprecio · Contexto · Riesgo"]
    end

    BT --> Productores
    Productores -->|Señal + Producer + UTC| Hub
    Hub --> I
    Hub --> K
    Hub --> L
    J --> L
```

### 2. Renderizado SharpDX tipo Bookmap, Order Flow sin Tick Replay y Persistencia Binaria Resiliente
* **`PureBookmap` + `PureBookmapEngine` (~3.120 LOC combinados):** Heatmap histórico de liquidez L2 en **SharpDX `OnRender`** (5 paletas, auto-contraste por percentil visible, filtro anti-spoofing), burbujas *pie-split* de volumen agresivo escaladas por área, líneas BBO + panel lateral COB, detección de Icebergs separados por lado (Ask vs. Bid), y **persistencia binaria compacta (`.pbm`)** con códec resiliente ante *frames* truncados y escritura por lotes fuera de OneDrive (`PureBookmapDiskStore`).
* **`PureOrderFlowPro` + `PureOrderFlowEngine` (~1.416 LOC combinados):** Motor de huella intrabarra (*Footprint* + patrones de Order Flow) **100 % histórico sin Tick Replay** sobre cualquier vela estándar o `Pure*BarsType`, usando una serie interna de 1 tick (`db\tick\`) y un motor C# 7.3 puro compartido para garantizar paridad 1:1 entre el gráfico y el *Strategy Analyzer*, con *object pooling* de `PureOfBar` para reducir presión sobre el GC.
* **Reconstrucción Fiel del Libro L2 ([`PureDepthBook`](samples/PureDepthBook.cs)):** Replicación completa por posición (`Insert` / `Update` / `Remove`) que elimina *ghost levels*, aplica *object pooling* (`PureDepthRow`) y filtra *spoofing / quote-stuffing* por persistencia mínima (`AgeLot`).

### 3. Control Center WPF, Riesgo Global de Cuenta y HUD Unificado en SuperDOM
* **`PureCommandCenterAddOn` (WPF):** Panel multi-instrumento con auto-descubrimiento de Charts y SuperDOM abiertos en 4 pestañas (*Confluencia viva*, *Scorecard Welford t/PF/MFE/MAE*, *Feed & Alertas* y *Salud & Sesión CME/ET*).
* **`PurePropRiskGuardAddOn` + [`PureAccountRiskEngine`](samples/PureAccountRiskEngine.cs):** Guardián global conectado a `Account.All` (manual SuperDOM + estrategias) con modos `MONITOR ONLY` / `ARMADO`, botón `FLATTEN & LOCK ACCOUNT`, Trailing Drawdown (Intraday o EOD con pico persistido atómicamente en JSON), Daily Loss Limit, Regularity Cap y blackouts macro.
* **`PureSessionJournalAddOn` + `PureTradeJournalEngine` + [`PureExecutionAnalytics`](samples/PureExecutionAnalytics.cs):** Reconstruye automáticamente cada operación completa (scale-in, cierres parciales, reversiones) enriquecida con la foto de `PureSignalHub`, fase CME/ET y *slippage* / *markout* real (`+1s/+5s/+30s`).
* **`PureDomHud` (SuperDOM):** Consolida en una única columna compacta (~95 px) lo que antes ocupaba múltiples columnas dispersas: Microestructura L1 (OFI, Queue Imbalance, línea dorada de Microprecio) + Contexto (`PureSignalHub` / Régimen / Vacío L2 / fase CME) + Riesgo Cuenta (`ARMED`/`LOCKED` y colchones de DD).

### 4. Velas Personalizadas con OHLC 100 % Real (`BarsTypes/`)
Diseñadas para resolver las limitaciones de las velas temporales clásicas y evitar las aperturas sintéticas/barras fantasma de UniRenko, con **OHLC 100 % real** y compatibles tanto con lectura de Order Flow (`PureOrderFlowPro`) como con exportación a Python (`PureBarsExportEngine` en [`HFT-Bot-ML-Showcase`](https://github.com/Nachovelher/HFT-Bot-ML-Showcase)):

| BarsType (ID NT8) | Modelo / Propósito | Garantías de Ingeniería |
| :--- | :--- | :--- |
| **`PureDeltaImbalanceBarsType`** (`910`) | **Delta Bars** (`Value2 = 0`) y **Volume Imbalance Bars (`VIB`, López de Prado)** (`Value2 > 0`) | 100 % histórico desde `db\tick\` sin Tick Replay; umbral adaptativo EWMA acotado a `[0.35x, 3.0x]` para evitar colapsos en rangos muertos o explosiones en noticias. |
| **[`PureDollarBarsType`](samples/PureDollarBarsType.cs)** (`911`) | **Dollar Bars** (volumen monetario nocional, López de Prado) | Cierra cada barra al negociar `Value` miles de dólares nocionales (`Σ precio × volumen × PointValue`). Se auto-ajusta en series multi-año cuando cambia el precio del activo, produciendo retornos más estacionarios. |
| **`PureReversalBarsType`** (`912`) | **Reversal Bars** estilo Sierra Chart (`Min range` + `Reversal` en ticks) | Crece mientras el precio avanza y cierra únicamente al cumplir rango mínimo + retroceso desde el extremo, conservando **Open/High/Low/Close 100 % reales** sin barras fantasma. |
| **`PureAdaptiveRangeBarsType`** (`913`) | **Range Bars adaptativas por ATR rodante de 1 minuto** | Calcula internamente el ATR 1m sin *look-ahead* y fija el rango objetivo de cada nueva barra como `(Value / 100) × ATR_1m` en ticks: un único ajuste sirve en VIX 12 y VIX 30 y en múltiples futuros (`MES`, `MNQ`, `MGC`, `MCL`, `M6E`). |

---

## ⚙️ Arquitectura del Ecosistema (`~23.400 LOC activos`)

```text
NinjaTrader 8/bin/Custom/
├── AddOns/                                 # 20 Motores compartidos y AddOns WPF (~8.360 LOC)
│   ├── Ventanas Control Center (WPF):      PureCommandCenterAddOn, PurePropRiskGuardAddOn,
│   │                                       PureSessionJournalAddOn
│   ├── Motores Order Flow & Heatmap:       PureBookmapEngine, PureOrderFlowEngine, PureDepthBook,
│   │                                       PureTopOfBook, PureFootprint, PurePullStackEngine
│   ├── Bus, Calendario & Régimen:          PureSignalHub, PureSessionCalendar, PureRegimeEngine,
│   │                                       PureTimeCalibration, PureShared
│   └── Riesgo, Diario, Auditoría & I/O:    PureAccountRiskEngine, PureTradeJournalEngine,
│                                           PureExecutionAnalytics, PureScorecard, PureCsvWriter, PureColumnBase
│
├── Indicators/Pure/                        # 38 Indicadores de Gráfico (~11.410 LOC)
│   ├── Heatmap L2 & Order Flow Pro:        PureBookmap (SharpDX), PureOrderFlowPro (1-tick histórico)
│   ├── Microestructura L1 & Tape:          PureL1Flow, PureTapeSpeed, PureSweepDetector,
│   │                                       PureVolumeDeltaFiltered, PureInventoryCostBasis, PureFeedDelay
│   ├── Libro Nivel 2 & Liquidez:           PureRestingImbalance, PurePullStack, PureLargestRestingOrders,
│   │                                       PureLevel2Tape, PureLevel2Changes, PureLiquidityVacuum
│   ├── Footprint, Subasta & Divergencias:  PureAbsorptionChart, PureAuction, PureDeltaTail,
│   │                                       PureEffortResult, PureDeltaDivergence
│   ├── Volume Profile, VWAP & Estructura:  PureValueArea, PureVolumeNodes, PureVwapSuite,
│   │                                       PureInitialBalance, PureLegProfiles, PureSessionLevels,
│   │                                       PureSwingZones, PureForecastRange, PureNextObstacle, PureAdrExhaustion
│   ├── Breadth, SMT, RVOL & Régimen:       PureTick, PureTickDivergence, PureRelativeStrength,
│   │                                       PureSmtDivergence, PureRvolByTime, PureRegime
│   └── Confluencia, Alertas & Auditoría:   PureConfluence, PureAlertEngine, PureSignalScorecard
│
├── BarsTypes/                              # 4 Tipos de Velas Personalizados con OHLC Real (~620 LOC)
│   ├── PureDeltaImbalanceBarsType.cs       # ID 910 — Delta Neto y VIB adaptativo (López de Prado)
│   ├── PureDollarBarsType.cs               # ID 911 — Dollar Bars nocionales (López de Prado)
│   ├── PureReversalBarsType.cs             # ID 912 — Reversal Bars estilo Sierra Chart (OHLC real)
│   └── PureAdaptiveRangeBarsType.cs        # ID 913 — Range Bars adaptativas por ATR rodante 1m
│
├── SuperDomColumns/                        # 6 Columnas Activas Consolidadas (~2.850 LOC) + 8 archivadas
│   ├── PureDomHud.cs                       # HUD unificado: L1 OFI/Microprecio + Contexto Hub + Riesgo Cuenta
│   ├── PureLastExecutedTrades.cs           # Volumen Bid/Ask ejecutado por nivel (cero allocs/frame)
│   ├── PureAbsorption.cs                   # Detector de absorción / iceberg (L1 Tape vs L2 Refill)
│   ├── PurePullStackColumn.cs              # Pulling & Stacking por precio con decaimiento exponencial
│   ├── PureSessionDelta.cs                 # Perfil de delta acumulado de toda la sesión por precio
│   └── PureSessionProfile.cs               # Perfil de volumen de sesión (1-tick BarsRequest + Live)
│
└── DrawingTools/                           # 1 Herramienta de Dibujo (~175 LOC)
    └── PureAnchoredVwap.cs                 # VWAP anclado interactivo de un clic arrastrable
```

👉 **[Ver el Catálogo Técnico Completo de los 69 Módulos Activos (`docs/CATALOGO_INDICADORES.md`)](docs/CATALOGO_INDICADORES.md)**

---

## 🚀 Instalación en NinjaTrader 8

1. Copia las carpetas `AddOns`, `BarsTypes`, `Indicators/Pure`, `SuperDomColumns` y `DrawingTools` dentro del directorio raíz de scripts personalizados de NinjaTrader 8:
   ```text
   Documentos\NinjaTrader 8\bin\Custom\
   ```
2. Abre el **NinjaScript Editor** en NinjaTrader 8 y pulsa **`F5`** para compilar `NinjaTrader.Custom.dll`.
3. Añade los indicadores desde **Pure**, selecciona las velas desde *Data Series → Type* (`Pure Delta/Imbalance`, `Pure Dollar`, `Pure Reversal`, `Pure Adaptive Range`), activa `PureDomHud` en el **SuperDOM** y abre las ventanas nativas desde **Control Center → New → Pure: Command Center / Prop Risk Guard / Session Journal**.

---

## ⚠️ Aviso Legal (*Disclaimer*)

Este software se proporciona **únicamente con fines educativos, de investigación en microestructura de mercado y desarrollo tecnológico**. Ningún indicador, métrica o señal generada constituye asesoramiento financiero ni recomendación de inversión.

## 📄 Licencia

Distribuido bajo la licencia **GNU General Public License v3.0 (GPLv3)**. Consulta el archivo [`LICENSE`](LICENSE) para más detalles.
