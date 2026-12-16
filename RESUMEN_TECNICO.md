# Resumen Técnico — AutoBot Jazz Roblox

Aplicación nativa de Windows en C# (`.NET 10` WinForms, x64) diseñada para jugar automáticamente juegos de ritmo de 4 carriles (`D`, `F`, `J`, `K`) en Roblox con mínimo consumo de CPU (<1%) y sin asignaciones de memoria en el bucle principal (0 GC por frame).

---

## 1. Stack y Configuración del Proyecto

- **Archivo de proyecto**: `AutoBotJazzRoblox.csproj`
- **Framework**: `net10.0-windows` (`WinExe`, `UseWindowsForms=true`)
- **Plataforma**: `x64` (`PlatformTarget=x64`)
- **Características habilitadas**: `Nullable=enable`, `ImplicitUsings=enable`, `AllowUnsafeBlocks=true`, `ApplicationHighDpiMode=PerMonitorV2`
- **Dependencias externas**: Ninguna (100% Win32 P/Invoke + .NET BCL)

---

## 2. Arquitectura y Módulos

```text
AUTOBOT JAZZ ROBLOX/
├── AutoBotJazzRoblox.csproj
├── Program.cs                  # Punto de entrada GUI y suite --self-test
├── Native/
│   └── Win32.cs                # P/Invoke Win32 (GDI, User32, WinMM) y KeyboardSender
├── Core/
│   ├── BotConfig.cs            # Configuración JSON (v4) y migración automática
│   ├── FastScreenStripCapture.cs # Captura de franja por BitBlt + CreateDIBSection
│   ├── ColorDetector.cs        # Conversión HSV, contraste centro-margen y detección de solo
│   └── BotEngine.cs            # Hilo de ejecución, 2-Line Speed Gate y cola de eventos
└── UI/
    ├── MainForm.cs             # Panel principal, telemetría y hotkeys globales (F6/F7)
    ├── OverlayForm.cs          # Overlay transparente click-through excluido de captura
    └── CalibrationForm.cs      # Calibración visual interactiva en 4 clics
```

### 2.1 Capa Nativa (`Native/Win32.cs`)
- **Captura GDI**: `GetDC`, `ReleaseDC`, `CreateCompatibleDC`, `DeleteDC`, `CreateDIBSection` (DIB *top-down* de 32 bpp usando `biHeight = -Height`), `SelectObject`, `BitBlt` (`SRCCOPY`), `DeleteObject`.
- **Inyección de teclado (`KeyboardSender`)**: Usa `SendInput` (`Marshal.SizeOf<INPUT>() == 40` bytes en x64) con **hardware scan codes** (`KEYEVENTF_SCANCODE = 0x0008`, `KEYEVENTF_KEYUP = 0x0002`):
  - `D` = `0x20`, `F` = `0x21`, `J` = `0x24`, `K` = `0x25`.
  - Incluye `ReleaseAll(...)` para liberar todas las teclas en una única llamada al detener o pausar.
- **Hotkeys y Ventana**: `RegisterHotKey`, `UnregisterHotKey`, `GetWindowLongPtrW`, `SetWindowLongPtrW` y `SetWindowDisplayAffinity` (`WDA_EXCLUDEFROMCAPTURE = 0x00000011`).
- **Temporización**: `timeBeginPeriod(1)` / `timeEndPeriod(1)` activos únicamente mientras el motor está corriendo.

### 2.2 Captura de Pantalla (`Core/FastScreenStripCapture.cs`)
- En lugar de capturar toda la pantalla, reserva **una sola vez** un DIB de tamaño mínimo (solo la franja necesaria) y reutiliza el mismo buffer en cada frame mediante `BitBlt`.
- Expone acceso directo `unsafe byte* BasePtr` y `Stride` (`Width * 4`) sin copias ni asignaciones administradas.

### 2.3 Detección de Color y Contraste (`Core/ColorDetector.cs`)
- **`RgbToHsv` y `MatchesHue`**: Conversión inline sin asignaciones que soporta *wrap-around* de tono (`HueMin > HueMax`) para carriles rojo/rosa (`F`).
- **`DetectNoteAtLine`**: Usada por el escáner de doble línea. Compara bloques `3×3` en el centro del carril (`localX ± 4`) contra sus márgenes laterales (`localX ± sideOffset`, donde `sideOffset = clamp(round(laneSpacing * 0.22), 14, 38)`). Requiere:
  - Diferencia de luminancia `dLuma = cLuma - bgLuma >= minDeltaLuma`.
  - Coincidencia de tono HSV del carril + saturación y brillo mínimos (diferenciados para cabeza `isHeadCheck=true` y cuerpo/cola `isHeadCheck=false`).
  - Al restar el fondo lateral a la misma altura `Y`, resulta inmune al brillo/color del entorno 3D del club.
- **`IsPlayfieldVisible`**: Verifica la presencia de la línea dorada horizontal de golpeo en los 3 puntos medios entre carriles (`D-F`, `F-J`, `J-K`) dentro de una ventana vertical de `±10 px` (`r >= 155, g >= 130, b >= 85, r >= b + 15` y contraste vertical `>= 25` respecto a `y ± 6`). Devuelve `true` si al menos 2 de 3 puntos medios están presentes.

### 2.4 Motor del Bot (`Core/BotEngine.cs`)
- Ejecuta en un hilo dedicado (`ThreadPriority.AboveNormal`, `IsBackground = true`) con pacing híbrido (`Thread.Sleep(1)` mientras falten `> 1.5 ms` y `Thread.SpinWait(20)` en el tramo final).
- Utiliza **dos capturas mínimas independientes**:
  1. `gateCapture` (a `TargetFps`, por defecto `240 FPS`): cubre únicamente la franja superior del escáner de doble línea (`Línea A` y `Línea B`).
  2. `hitLineCapture` (a `10 Hz`, cada `100 ms`): cubre la línea de golpeo inferior para `IsPlayfieldVisible`.
- **Escáner de Doble Línea (*2-Line Speed Gate*)**:
  - **Línea B** se ubica `ScanDistancePx` píxeles por encima de `lane.Y`.
  - **Línea A** se ubica `GetGateGapPx()` píxeles por encima de **Línea B** (`clamp(round(laneSpacing * 0.65), 40, 100)`).
  - Cuando una nota cruza **Línea A** (`tA`) y luego **Línea B** (`tB`), si `20 ms <= (tB - tA) <= 600 ms`, actualiza la velocidad de caída mediante EMA (`speed = speed * 0.65 + (gap / dt) * 0.35`).
  - Programa en la cola `events[i]` (`ScheduledKeyEvent(ExecuteAtMs, KeyDown)`):
    - `KeyDown` en `nowMs + (scanDist[i] / speed) + TimingTrimMs`.
    - `KeyUp` cuando el cuerpo/cola deja de detectarse en **Línea B** durante `ReleaseConfirmFrames` frames: `max(nowMs + delayMs, lastScheduledPressMs + 28.0)`.
- **Auto-Pausa en Solos**: Si `AutoPauseOnSolo` está activo y `IsPlayfieldVisible` falla 4 veces consecutivas (~400 ms), limpia todas las colas, libera todas las teclas y marca `IsPausedForSolo = true` hasta que reaparezcan los carriles.

### 2.5 Interfaz de Usuario (`UI/`)
- **`MainForm.cs`**:
  - Botón Iniciar/Detener (`F6`), Calibración en 4 clics, botón `Auto (16:9)`, checkboxes `Mostrar Overlay (F7)`, `Siempre visible` y `Auto-pausa en Solos`.
  - Controles numéricos: `Altura Escáner (px)`, `Ajuste Timing (ms)` (`-80` a `+80`), `Contraste Nota (Luma)` (`10` a `60`), `FPS objetivo` (`60` a `500`).
  - Telemetría en vivo (`FPS | Delay: XX ms`), estado (`● DETENIDO`, `● ACTIVO`, `● PAUSA (SOLO)`) e indicadores por carril (`D`, `F`, `J`, `K`, mostrando `·H` durante holds).
- **`OverlayForm.cs`**:
  - Ventana transparente, *click-through* (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) y **excluida de captura de pantalla** mediante `WDA_EXCLUDEFROMCAPTURE` para evitar retroalimentación visual en `BitBlt`.
  - Dibuja **Línea A** (discontinua), **Línea B** (caja de puerta de velocidad) y los receptores inferiores.
- **`CalibrationForm.cs`**:
  - Overlay semitransparente a pantalla completa que captura 4 clics consecutivos (`D`, `F`, `J`, `K`) usando `PointToScreen` para compatibilidad con escalado DPI y multi-monitor.

---

## 3. Configuración (`Core/BotConfig.cs` — `config.json` v4)

| Parámetro | Valor por defecto | Descripción |
| :--- | :--- | :--- |
| `ConfigVersion` | `4` | Versión del esquema con migración automática conservando coordenadas `X/Y`. |
| `ScanDistancePx` | `round(0.28 * height)` | Distancia vertical desde la línea de golpeo hasta la Línea B. |
| `TimingTrimMs` | `0` | Compensación manual en ms (`-80` a `+80`). |
| `HeadContrastMinLuma` | `24` | Contraste mínimo centro-margen para entrada de nota. |
| `TailContrastMinLuma` | `16` | Contraste mínimo centro-margen para sostener cola *hold*. |
| `TargetFps` | `240` | Frecuencia objetivo del bucle de escaneo. |
| `ReleaseConfirmFrames` | `2` | Frames consecutivos sin señal en Línea B para programar `KeyUp`. |
| `AutoPauseOnSolo` | `true` | Pausa automática cuando desaparecen los carriles durante solos. |

---

## 4. Compilación y Verificación (`--self-test`)

```powershell
# Compilar en Release
dotnet build -c Release

# Ejecutar pruebas automáticas (sin GUI) contra capturas de referencia
.\bin\Release\net10.0-windows\AutoBotJazzRoblox.exe --self-test "<ruta_captura_activa.jpg>" "<ruta_captura_solo.jpg>"
```

La suite `--self-test` en `Program.cs` valida:
1. Tamaño exacto de `Win32.INPUT` (`40` bytes en x64).
2. Conversión `RgbToHsv` y *wrap-around* de `MatchesHue`.
3. Detección de nota corta, cabeza/cola de *hold*, ausencia de falsos positivos en zonas vacías y cálculo de velocidad/delay del *Speed Gate*.
4. Detección de carriles activos (`IsPlayfieldVisible == true`) y estado de solo (`IsPlayfieldVisible == false`).

---

## 5. Evolución Técnica del Proyecto

1. **v1 (Detección directa en receptor)**: Captura DIB mínima + HSV por porcentaje de píxeles en la línea inferior + calibración en 4 clics y hotkeys globales.
2. **v2 (Solos + colas delgadas)**: Detección de la línea dorada horizontal (`IsPlayfieldVisible`) para pausar en solos y análisis por mejor franja vertical de 3 px para colas.
3. **v3 (Look-Ahead + contraste centro-margen)**: Sustracción de fondo comparando el centro del carril contra sus márgenes laterales y sensores superiores anticipados.
4. **v4 (Actual — 2-Line Speed Gate + Fix Overlay)**: Escaneo anticipado a mitad de carril con medición de velocidad real y cola de eventos temporizados, mini-captura separada a 10 Hz para solos y `WDA_EXCLUDEFROMCAPTURE` en el overlay.
