# 📘 Catálogo Técnico Completo — Suite Pure (NinjaTrader 8)

Referencia detallada de los **69 módulos C# activos (~23.400 LOC; ~25.900 LOC incluyendo 8 columnas SuperDOM legacy archivadas)** que componen el ecosistema **Pure** para NinjaTrader 8 (probado sobre NinjaTrader `8.1.7.2+`).

---

## 🧭 Resumen de Requisitos de Datos por Herramienta

Para evitar configuraciones erróneas en tiempo real o en histórico, cada herramienta declara explícitamente qué nivel de datos consume:

* **Barras Estándar / Serie interna 1-Tick (`db\tick\` sin Tick Replay):** Calcula sobre OHLCV de barra o datos históricos de tick con bid/ask nativos. Funciona inmediatamente en histórico y *Strategy Analyzer* sin activar *Tick Replay*.
* **Nivel 1 (Tape / Prints `OnMarketData`):** Clasifica agresor compra/venta e inspecciona el *best bid / best ask*. Para reconstruir el histórico pasado exige **Tick Replay** activo en el *Data Series*; sin él, calcula en tiempo real desde que arranca el gráfico.
* **Nivel 2 (Profundidad de Libro `OnMarketDepth`):** Opera sobre la cola completa de órdenes límite por posición (`PureDepthBook`). Funciona en **tiempo real** o *Market Replay* con datos L2 grabados (y `PureBookmap` persiste el mapa de calor en `.pbm` para recargarlo al reiniciar).

---

## 1. Indicadores de Gráfico (`Indicators/Pure/` — 38 Estudios · ~11.410 LOC)

### 1.1 Heatmap L2 y Motor Order Flow Pro (Flagship)

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureBookmap`** | Overlay (SharpDX) | Nivel 2 + L1 (+ `.pbm`) | Opcional (`Iceberg`/`Absorption`/`PullStack`) | Indicador tipo **Bookmap** en SharpDX `OnRender`: heatmap histórico de liquidez L2 (5 paletas, auto-contraste por percentil visible, curva gamma, filtro anti-spoofing vía `PureDepthBook`), burbujas *pie-split* de volumen agresivo escaladas por área, líneas BBO + panel lateral COB, marcadores de Icebergs/Absorción/Pull-Stack y persistencia binaria compacta `.pbm` asíncrona fuera de OneDrive. |
| **`PureOrderFlowPro`** | Overlay (SharpDX) | Serie interna 1-Tick (`db\tick\`, sin Tick Replay) | Patrones Order Flow | Motor avanzado de métricas de vela y patrones Order Flow **100 % histórico sobre cualquier gráfico normal** (1m, 3m, 5m, Range, `Pure*BarsType`) sin barras Volumetric ni Tick Replay. Respaldado por `PureOrderFlowEngine` para garantizar paridad 1:1 entre gráfico y estrategias. |

---

### 1.2 Microestructura L1, Cinta (*Tape*) y Flujo de Órdenes

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureL1Flow`** | Panel | Nivel 1 (Top-of-Book) | `Microstructure` | Implementa tres modelos académicos sobre el mejor nivel (`PureTopOfBook`): **OFI** (Cont, Kukanov & Stoikov 2014), **Microprecio** (Stoikov 2018) y **Queue Imbalance** ($[-1, +1]$). Expone `Ofi`, `MicroDevTicks` y `QueueImb` como series. |
| **`PureTapeSpeed`** | Panel | Nivel 1 (Tape) | `TapeBurst` | Velocidad de la cinta en *prints por segundo* sobre ventana rodante frente a línea base EMA temporal (`PureTimeEma`) calibrada por franja horaria (`PureTimeCalibration`). Detecta estallidos (*bursts* $\ge \text{BurstMultiple} \times \text{baseline}$). |
| **`PureSweepDetector`** | Overlay | Nivel 1 (Tape) | `Sweep` | Reconstruye órdenes de mercado institucionales fragmentadas (`PureOrderGroup`) que barren múltiples niveles de precio consecutivos en milisegundos. |
| **`PureVolumeDeltaFiltered`** | Panel | Nivel 1 / Tick Replay | — | Delta de volumen filtrando órdenes consolidadas por tamaño en **hasta 3 rangos simultáneos** (flujo minorista vs. lotes institucionales), por barra o acumulado. |
| **`PureInventoryCostBasis`** | Overlay | Nivel 1 / Tick Replay | `EffortResult` | Dos VWAP separados del tape desde inicio de sesión: *cost basis* de compradores agresivos y vendedores agresivos para detectar inventario atrapado (*trapped inventory*). |
| **`PureFeedDelay`** | Panel + Badge | Nivel 1 (Tiempo real) | — | Mide el desfase entre el timestamp oficial del exchange (`e.Time`) y el reloj local en cada print frente a su EMA para detectar degradación o congelamiento del feed. |

---

### 1.3 Dinámica del Libro de Órdenes Nivel 2 (DOM / Liquidez en Reposo)

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureRestingImbalance`** | Panel ($-100..+100$) | Nivel 2 (`PureDepthBook`) | `BookImbalance` | Oscilador del desequilibrio de liquidez en reposo sobre los mejores $N$ niveles con **filtro anti-spoofing**: solo computa liquidez que ha persistido más de `MinLifetimeMs` ms en el libro. |
| **`PurePullStack`** | Panel | Nivel 2 + Tape L1 | `PullStack` | Separa **stacking** (liquidez añadida defendiendo precio) de **pulling** (cancelaciones reales descontando el volumen ejecutado en el tape vía `PurePullStackEngine`). |
| **`PureLargestRestingOrders`** | Panel + Overlay | Nivel 2 | — | Rastrea la mayor orden límite visible en *bid* y *ask* dentro de los primeros $N$ niveles y marca murallas institucionales en el gráfico. |
| **`PureLevel2Tape`** | Overlay | Nivel 2 + Tape L1 | — | Cinta visual sobre las velas de eventos significativos de profundidad (`Add >= AppearThreshold` y retiradas reales `Pull >= PullThreshold`). |
| **`PureLevel2Changes`** | Panel | Nivel 2 | — | Tasa de actividad del libro L2 (`Add`/`Update`/`Remove` por segundo) como indicador adelantado de expansiones de volatilidad. |
| **`PureLiquidityVacuum`** | Panel ($0..100$) | Nivel 1 + Nivel 2 | `Vacuum` *(Estado)* | **Filtro de «No Operar»:** detecta retirada de *market makers* combinando ensanchamiento de spread, caída de ritmo de *quotes* y adelgazamiento del libro L2 (evaluado por evento y timer de 250 ms). |

---

### 1.4 Huella Intrabarra (*Footprint*), Absorción y Divergencias de Esfuerzo

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureAbsorptionChart`** | Overlay | Footprint L1 o L2 Refill | `Absorption` | Detecta absorción pasiva mediante dos motores seleccionables: **1) Footprint (L1 / Tick Replay)** en extremos con rechazo al cierre; **2) L2 Refill** (recarga pasiva en el libro tras ejecuciones en el tape). |
| **`PureAuction`** | Overlay | Footprint L1 / Tick Replay | `StackedImbalance` | Analiza `PureFootprint`: **imbalances diagonales apilados** ($\ge 3$ niveles consecutivos proyectados como S/R) y **subastas sin terminar (*Unfinished Auctions*)** en extremos de barra. |
| **`PureDeltaTail`** | Panel + Overlay | Footprint L1 / Tick Replay | `DeltaTail` | Explota `MaxDelta`/`MinDelta` intrabarra para detectar **mechas de delta (*Delta Flips*)** cuando una excursión extrema devuelve $\ge \text{MinGivebackRatio}$ antes del cierre. |
| **`PureEffortResult`** | Panel + Overlay | Nivel 1 (Tape) | `EffortResult` | Divergencia **Esfuerzo vs. Resultado**: volumen agresivo extremo (calibrado por franja horaria) con desplazamiento de precio casi nulo en ticks. |
| **`PureDeltaDivergence`** | Panel + Overlay | Nivel 1 / Tick Replay | `DeltaDivergence` | Compara el delta acumulado exacto entre extremos estructurales de swing (`PureSwingTracker`) para detectar agotamiento comprador/vendedor. |

---

### 1.5 Perfil de Volumen (*Volume Profile*), VWAP, Estructura y Gestión de Salidas

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureValueArea`** | Overlay | Barras (Sin Tick Replay) | — | **POC**, **VAH** y **VAL** en desarrollo de la sesión actual (`PureVolumeProfile`) y niveles horizontales de las últimas $N$ sesiones. |
| **`PureVolumeNodes`** | Overlay | Barras (Sin Tick Replay) | `Retest` | Detecta **LVNs** (*Low Volume Nodes*) y **HVNs** secundarios en la sesión actual y previa; publica `Retest` al rechazar un LVN al cierre. |
| **`PureVwapSuite`** | Overlay | Barras (Sin Tick Replay) | — | VWAP de sesión con bandas $\pm 1\sigma$/$\pm 2\sigma$, semanal, mensual, hasta 3 VWAPs rodantes a $N$ sesiones y VWAP anclado manual por fecha/hora. |
| **`PureInitialBalance`** | Overlay + Badge | Barras (Sin Tick Replay) | — | **Initial Balance (IB)** y **Opening Range (OR)** con extensiones ($\pm 0{,}5\times..2{,}0\times$) y clasificación estadística frente al ancho medio histórico. |
| **`PureLegProfiles`** | Overlay | Barras + Tape opcional | — | Perfiles de volumen tramo a tramo (*leg-to-leg*) sobre swings zigzag con rectángulo de área de valor, POC y delta agresor del tramo. |
| **`PureSessionLevels`** | Overlay | Barras (Sin Tick Replay) | — | Máximo, mínimo y apertura de hasta 3 ventanas horarias/killzones (Asia, Londres, NY con DST) más OHLC previo y *Settlement*. |
| **`PureSwingZones`** | Overlay | Barras (Sin Tick Replay) | — | *Clustering* de pivotes históricos a menos de `ZoneTicks` con opacidad escalada por número de toques. |
| **`PureForecastRange`** | Overlay | Barras (Sin Tick Replay) | — | Proyecta el rango diario esperado según la fracción histórica completada en cada franja horaria. |
| **`PureNextObstacle`** | Overlay + HUD | Barras (Sin Tick Replay) | — | **Mapa de obstáculos y ratio R:R instantáneo:** calcula internamente VWAP ($\pm 1\sigma/\pm 2\sigma$), POC/VAH/VAL (actual y previo), PDH/PDL/PDC, Session H/L e IBH/IBL, mostrando el obstáculo más cercano arriba/abajo en ticks y el R:R geométrico. Expone `ResistanceTicks` y `SupportTicks` para estrategias. |
| **`PureAdrExhaustion`** | Overlay + Badge | Barras (Sin Tick Replay) | — | **Agotamiento intradía por ADR** (100 % y 125 % del *Average Daily Range* de las últimas $N$ sesiones) + Chandelier / ATR Trailing Stop visual y badge de % de ADR consumido. |

---

### 1.6 Amplitud (*Breadth*), Divergencia Intermercado (SMT), RVOL y Régimen

| Indicador | Tipo | Datos Requeridos | Publica a `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureTick`** | Panel | Índice `TICK` o Cesta | `BreadthExtreme` | Doble motor: `RealIndex` (`TICK`, `TICKQ`, `TICKDJ`) o `Basket` sintético en tiempo real contando *upticks* menos *downticks* sobre una cesta configurable. |
| **`PureTickDivergence`** | Panel + Overlay | Índice `TICK` o Cesta | `TickDivergence` | Divergencias clásicas y ocultas entre swings del precio y la amplitud (`CumulativeTick`, `InstantTick`, `TickDelta`). |
| **`PureRelativeStrength`** | Panel | Barras (2 instrumentos) | `RelativeStrength` | Diferencia de variación porcentual desde la apertura entre un activo de referencia y el gráfico (ej. `MES` vs `MNQ`). |
| **`PureSmtDivergence`** | Overlay | Barras (2 instrumentos, sin Tick Replay) | — | **Divergencia intermercado SMT (*Smart Money Technique*):** compara máximos/mínimos de swing frente a un activo gemelo (p. ej. `MNQ` vs `MES`) sobre toda la ventana del tramo para absorber desfases habituales de 1–3 barras entre índices. |
| **`PureRvolByTime`** | Panel | Barras (Sin Tick Replay) | — | **Volumen relativo a la misma hora del día (*RVOL intradía* anti-lookahead):** compara el volumen de barra o acumulado de sesión frente a la media histórica de exactamente ese mismo minuto del día (`>= 1.5` participación institucional; `<= 0.7` lateral muerto). |
| **`PureRegime`** | Panel + Badge | Barras (Sin Tick Replay) | `Regime` *(Estado)* | Clasifica el régimen de mercado sin *look-ahead* combinando `VolRatio` (ATR actual vs. media), `VolumeRatio` horario y *Efficiency Ratio* de Kaufman. |

---

### 1.7 Confluencia, Motor de Alertas y Auditoría Estadística (*Scorecard*)

| Indicador | Tipo | Datos Requeridos | Rol en `PureSignalHub` | Descripción Técnica y Lógica de Cálculo |
| :--- | :---: | :---: | :---: | :--- |
| **`PureConfluence`** | Panel ($-100..+100$) | Eventos `PureSignalHub` | Consumidor | Sintetiza las señales frescas del instrumento con **decaimiento exponencial** (*half-life*), consenso mínimo (`MinAgreeingSources`) y amortiguación ante vacío de liquidez. |
| **`PureAlertEngine`** | Invisible | Eventos `PureSignalHub` | Consumidor (Singleton) | Emite alertas nativas de NinjaTrader con *Singleton Guard* atómico en el hub (evita alertas duplicadas con múltiples gráficos abiertos). |
| **`PureSignalScorecard`** | Overlay (Tabla) | Eventos `PureSignalHub` + L1 | Auditor Cuantitativo | Evalúa cada disparo sobre el *mid-price* real a **+5 s, +30 s, +1 min y +5 min**, **MFE/MAE**, tasa de acierto, **estadístico $t$** y expectativa neta tras `CostTicks`, exportando asíncronamente vía `PureCsvWriter`. |

---

## 2. Tipos de Velas Personalizados (`BarsTypes/` — 4 Módulos · ~620 LOC)

Todas las velas se construyen desde datos de tick con **OHLC 100 % real** (sin aperturas sintéticas ni barras fantasma) y son 100 % históricas sin activar *Tick Replay*:

| BarsType | ID NT8 | Descripción Técnica |
| :--- | :---: | :--- |
| **`PureDeltaImbalanceBarsType`** | `910` | **Delta Bars (`Value2 = 0`) y Volume Imbalance Bars (`VIB`, López de Prado, `Value2 > 0`):** cierra cada vela al alcanzar `|Delta acumulado| = |AskVol - BidVol| >= umbral`. En modo VIB, el umbral se adapta dinámicamente mediante EWMA de ticks/vela y tasa de desequilibrio acotada a `[0.35x, 3.0x]` para evitar colapsos en laterales o explosiones en noticias. |
| **[`PureDollarBarsType`](../samples/PureDollarBarsType.cs)** | `911` | **Dollar Bars (López de Prado):** cierra cada vela cuando el volumen monetario nocional (`Σ precio × volumen × PointValue`) alcanza `Value × $1.000`. Se auto-escala en backtests multi-año frente a cambios de nivel del precio. |
| **`PureReversalBarsType`** | `912` | **Reversal Bars estilo Sierra Chart:** la barra continúa creciendo mientras avanza el precio y cierra únicamente cuando alcanza `Value` ticks de rango mínimo **y** retrocede `Value2` ticks desde el extremo activo, conservando OHLC 100 % real. |
| **`PureAdaptiveRangeBarsType`** | `913` | **Adaptive Range Bars (ATR 1m sin look-ahead):** mantiene el True Range rodante de los últimos `Value2` minutos completados y fija el rango objetivo de cada nueva vela en `(Value / 100) × ATR_1m` redondeado a ticks, adaptándose automáticamente a regímenes de volatilidad y distintos futuros. |

---

## 3. Columnas para SuperDOM (`SuperDomColumns/` — 6 Activas · ~2.850 LOC)

Todas las columnas heredan de `PureColumnBase` y optimizan el renderizado por fila sin asignar objetos por frame:

| Columna SuperDOM | Descripción Funcional |
| :--- | :--- |
| **`PureDomHud`** *(Nueva · 956 LOC)* | **HUD unificado compacto (~95 px)** que consolida 3 bloques activables sin huecos: **1) Microestructura L1** (OFI, Queue Imbalance, desviación y línea horizontal dorada exacta del Microprecio de Stoikov); **2) Contexto** (`PureSignalHub`, Régimen, Vacío L2 y fase CME/NEWS); **3) Riesgo Cuenta** (`PurePropRiskGuardAddOn`: estado `ARMED`/`MONITOR`/`LOCKED`, PnL diario, colchón de Trailing DD y contratos abiertos). |
| **`PureLastExecutedTrades`** *(816 LOC)* | Volumen ejecutado en *Bid* y *Ask* por nivel con delta horizontal/diagonal, imbalances apilados, memoria de nivel y auto-refresco. Optimizado con buffers reutilizables sin asignaciones por frame, claves cuantizadas por tick (`PurePriceMath.PriceToKey`) y publicación en `PureSignalHub` fuera de `lock(SuperDom.Rows)`. |
| **`PureAbsorption`** | Cruza ejecuciones del tape (L1) con recargas de profundidad (L2) por precio para estimar *icebergs* / absorción pasiva y publica `Absorption` al hub. |
| **`PurePullStackColumn`** | Vista nivel a nivel del *stacking* y *pulling* conciliado contra ejecuciones con decaimiento exponencial (`PurePullStackEngine`). |
| **`PureSessionDelta`** | Perfil de delta acumulado de toda la sesión por precio sin reinicios. |
| **`PureSessionProfile`** | Perfil de volumen de sesión en la escalera del DOM (`BarsRequest` de 1 tick + vivo) con POC y área de valor (VAH/VAL). |

> *Nota de mantenimiento:* 8 columnas individuales anteriores (`PureBookState`, `PureConsolidatedTape`, `PureDomContext`, `PureDwellTime`, `PureOfiMicroprice`, `PureQueuePosition`, `PureRiskBadge`, `PureStopProjection`, ~2.475 LOC) se conservan archivadas en `SuperDomColumns/_archived/` tras ser consolidadas en `PureDomHud` y `PureBookmap`.

---

## 4. Motores Compartidos y AddOns WPF (`AddOns/` — 20 Módulos · ~8.360 LOC) y `DrawingTools/` (1)

### 4.1 Ventanas Nativas de Control Center (WPF `AddOnBase`)
| Archivo | Propósito de Ingeniería |
| :--- | :--- |
| **`AddOns/PureCommandCenterAddOn.cs`** | Ventana WPF multi-instrumento (*Control Center → New → Pure: Command Center*) con auto-descubrimiento de Charts/SuperDOM abiertos y 4 pestañas en vivo: **Confluencia**, **Scorecard** (Welford $t$, PF, neto, MFE/MAE + CSV), **Feed & Alertas** y **Salud & Sesión CME/ET**. |
| **`AddOns/PurePropRiskGuardAddOn.cs`** | Guardián global de riesgo Prop Firm conectado a `Account.All` (operativa manual + estrategias) con barras de margen en vivo, modo `MONITOR ONLY` / `ARMADO`, botón `FLATTEN & LOCK ACCOUNT` y persistencia atómica fuera de OneDrive. |
| **`AddOns/PureSessionJournalAddOn.cs`** | Diario automático de trades en WPF conectado a `Account.All` + `PureTradeJournalEngine` con KPIs en vivo, notas editables por operación y exportación CSV fuera de OneDrive. |

### 4.2 Motores Compartidos en C# Puro (sin UI; testeables fuera de NT8)
| Archivo | Propósito de Ingeniería |
| :--- | :--- |
| **`AddOns/PureBookmapEngine.cs`** | Motor compartido tipo Bookmap (1.503 LOC, 0 refs NT8/SharpDX): snapshots L2 por barra con copia segura `CopyRenderState`, clustering de *Volume Dots*, Icebergs separados por lado, códec binario resiliente `.pbm` y `PureBookmapDiskStore` por lotes anti-OneDrive. |
| **`AddOns/PureOrderFlowEngine.cs`** | Motor compartido de métricas de vela y patrones Order Flow (paridad 1:1 indicador ↔ estrategias, pool de `PureOfBar` para reducir GC y topes defensivos ante picos extremos). |
| **[`AddOns/PureAccountRiskEngine.cs`](../samples/PureAccountRiskEngine.cs)** | Motor puro de reglas Prop Firm: Trailing Drawdown (Intraday/EOD con pico atómico JSON), Daily Loss Limit, Regularity Cap, Max Open Contracts y blackout macro. |
| **`AddOns/PureTradeJournalEngine.cs`** | Reconstrucción automática de trades completos (scale-in, cierres parciales, reversiones) enriquecidos con foto de `PureSignalHub`, fase CME y *slippage* real vs. BBO. |
| **[`AddOns/PureExecutionAnalytics.cs`](../samples/PureExecutionAnalytics.cs)** | Calidad de ejecución real: `SlippageVsTouchTicks`, `SlippageVsMidTicks` y *markout* a `+1s`, `+5s` y `+30s` para medir selección adversa tras cada *fill*. |
| **[`AddOns/PureSessionCalendar.cs`](../samples/PureSessionCalendar.cs)** | Calendario centralizado de futuros CME: conversión a NY ET con DST nativo, rollover 18:00 ET, clasificación de fase de sesión y blackouts macro (`news_calendar.csv`). |
| **`AddOns/PureRegimeEngine.cs`** | Clasificador de régimen en C# puro con buffers circulares de tamaño fijo (cero asignaciones por barra: `TrendUp`, `TrendDown`, `RangeBalanced`, `HighVolExpansion`, `ThinLiquidity`). |
| **[`AddOns/PureSignalHub.cs`](../samples/PureSignalHub.cs)** | Bus *pub/sub* estático y *thread-safe* particionado por instrumento con aislamiento de excepciones por suscriptor, identidad `Producer`, `PublishedUtc` y diccionarios anidados sin concatenaciones en *hot-path*. |
| **[`AddOns/PureDepthBook.cs`](../samples/PureDepthBook.cs)** | Réplica completa del libro L2 indexada por posición (sin niveles fantasma), pool de `PureDepthRow` y seguimiento de antigüedad (`AgeLot`) anti-spoofing. |
| **[`AddOns/PureTopOfBook.cs`](../samples/PureTopOfBook.cs)** | Motor matemático puro de OFI (Cont et al. 2014), Microprecio (Stoikov 2018) y *Queue Imbalance* con tolerancia *epsilon* y guarda contra libro cruzado. |
| **`AddOns/PureFootprint.cs`** | Matriz bid/ask por nivel y barra con `MaxDelta`, `MinDelta`, POC de barra e imbalances diagonales. |
| **`AddOns/PurePullStackEngine.cs`** | Conciliación de variaciones L2 contra ejecuciones L1 cuantizada a `TickSize` con poda automática. |
| **`AddOns/PureScorecard.cs`** | Motor estadístico de evaluación multi-horizonte (`+5s..+5m`, MFE/MAE, Welford $t$) desacoplado de la interfaz. |
| **`AddOns/PureShared.cs`** | Primitivas comunes (`PureTapeReader`, `PurePriceMath`, `PureVolumeProfile`, `PureOrderGroup`, `PureTimeEma`, `PureBarSplit`). |
| **[`AddOns/PureTimeCalibration.cs`](../samples/PureTimeCalibration.cs)** | Calibrador intradía por bloques de 30 minutos con media y varianza Welford + persistencia CSV entre reinicios. |
| **[`AddOns/PureCsvWriter.cs`](../samples/PureCsvWriter.cs)** | Cola acotada + drenaje asíncrono por lotes (`Task`), cerrojo por ruta y reintentos ante bloqueos de OneDrive. |
| **`AddOns/PureColumnBase.cs`** | Clase base abstracta para columnas SuperDOM con plumas/pinceles WPF congelados DPI-aware y fuente reactiva. |
| **`DrawingTools/PureAnchoredVwap.cs`** | Herramienta de dibujo interactiva de un clic para anclar un VWAP dinámico arrastrable a cualquier vela. |
