# AutoBot Jazz Roblox

Bot nativo en C# (.NET 10) de ultra bajo consumo (<1% CPU, ~20 MB RAM) para jugar automáticamente juegos de ritmo de 4 carriles (`D`, `F`, `J`, `K`) en Roblox, compatible con notas cortas y notas largas (hold).

## Requisitos

- Windows 10/11 (x64)
- [.NET 10 SDK / Desktop Runtime](https://dotnet.microsoft.com/) (para compilar o ejecutar)

## Compilar y ejecutar

```powershell
dotnet build -c Release
.\bin\Release\net10.0-windows\AutoBotJazzRoblox.exe
```

## Uso rápido

1. Abre Roblox y entra a una canción (en pantalla completa o ventana sin bordes).
2. Haz clic en **Calibrar Carriles (4 clics)** y presiona sobre el centro de cada carril (`D`, `F`, `J`, `K`) encima de la línea de golpeo.
   - Si juegas en 16:9 estándar, también puedes probar **Auto (16:9)** para una posición inicial rápida.
3. Presiona **`F6`** para **Iniciar / Detener** el bot.
4. Presiona **`F7`** para **Mostrar / Ocultar** el overlay transparente de calibración.

## Cómo funciona el Escáner a Mitad de Carril

- **Doble línea de escaneo (Línea A y Línea B)**: el bot lee las notas arriba a mitad de carril (lejos de los receptores y textos de `PERFECTO`/`SUELTAR`) midiendo el contraste contra los márgenes laterales del mismo carril.
- **Cálculo automático de velocidad**: cuando una nota cruza la Línea A y luego la Línea B, calcula su velocidad real y programa el instante exacto de `KeyDown` y `KeyUp` al llegar a la línea de golpeo.
- **Altura Escáner (px)**: distancia desde la línea de golpeo hasta la Línea B (sube o baja el escáner en pantalla).
- **Ajuste Timing (ms)**: ajuste fino en milisegundos (`-80` a `+80`). Si las notas caen un poco tarde (`+15 ms`), pon `-15`; si caen temprano (`-15 ms`), pon `+15`.
- **Contraste Nota (Luma)**: sensibilidad del escáner frente al fondo del club (`24` por defecto).
- **Auto-pausa en Solos**: activado por defecto. Detecta cuando desaparecen los 4 carriles durante el solo de otro jugador, suelta todas las teclas, muestra `● PAUSA (SOLO)` y reanuda al instante cuando regresan los carriles.
- **FPS objetivo**: por defecto `240` FPS (~4.1 ms por frame) con temporización de bajo consumo.
