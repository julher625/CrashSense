# CrashSense

DualSense (PS5 controller) support for **Crash Bandicoot N. Sane Trilogy** on PC:

- **PlayStation button prompts**: the game only recognises the original DualShock 4, so CrashSense presents one.
- **Triggers you actually use**: the trilogy barely uses L2/R2, so CrashSense gives them moves:
  **L2 = spin** (with a gun-style click right where the spin fires) and **R2 = crouch / slide / body slam**
  (with firm resistance). The face buttons keep working as usual.
- **A controller that reacts to what happens in the game**: CrashSense reads the game's counters (read-only) and
  gives each event its own feel:

  | In the game | On the DualSense |
  |---|---|
  | Wumpa fruit | light tick, quick trigger shiver, yellow flash |
  | Crate broken | short thump in the hands and triggers, orange flash |
  | Life gained | happy rumble, green flash |
  | Life lost | heavy hit, triggers at full strength, red lightbar |
  | Aku Aku mask picked up / lost | soft golden pulse / hard hit |
  | Masks held | shown on the player LEDs; the lightbar shimmers gold for exactly as long as Aku Aku's invincibility lasts |
| **Invincible (3 masks)** | **HD haptics: the game's own audio — the invincibility music and every sound — plays on the DualSense's haptic motors** (USB) |

- **HD haptics while invincible**: over USB the DualSense is a 4-channel sound card whose channels 3-4 drive the
  haptic motors, like PS5 games do. While Aku Aku makes you invincible, CrashSense captures the game's audio
  (only the game, through Windows process loopback) and plays it on those motors, left and right.
- **Rumble and lightbar**: the game's own rumble also reaches the DualSense and the triggers, and the lightbar
  glows Crash orange.
- Works over **USB and Bluetooth**. Standalone: no DS4Windows, DSX or Steam Input needed.

> **Status: early / experimental.** The DualSense protocol and the effects are tested; in-game behaviour is still
> being tuned. Feedback and issues are welcome.

[Español más abajo](#en-español)

## How it works

```
DualSense ──USB/BT──▶ CrashSense ──▶ virtual DualShock 4 (ViGEm) ──▶ Crash N. Sane Trilogy
    ▲                     │                                               │
    └── triggers, rumble, ◀── feedback engine ◀── rumble + lightbar ──────┤
        lightbar                   ▲                                      │
                                   └──── fruit, crates, lives, masks ─────┘
                                         (read from the game's memory)
```

The game doesn't know what a DualSense is, and the trilogy has no adaptive-trigger code. CrashSense sits in the
middle: it turns your DualSense into a virtual DualShock 4 the game understands, listens to the rumble the game
sends back, and turns that into trigger effects, rumble and light on the DualSense. HidHide hides the real
DualSense from the game so it doesn't see two controllers.

To know *what* happened, CrashSense reads the fruit, crate, life and mask counters about 30 times a second through
pointer paths from the `.exe` (`ReadProcessMemory`, read-only: it never writes to the game or injects code). The
paths come from the community Cheat Engine table and survive level changes and the November 2026 game update. If a
future update moves them, they can be fixed in the settings (`punteros`) without a new build.

## Requirements

- Windows 10/11 (64-bit)
- [ViGEm Bus Driver](https://github.com/nefarius/ViGEmBus/releases) (required; creates the virtual controller)
- [HidHide](https://github.com/nefarius/HidHide/releases) (recommended; hides the real DualSense from the game)
- A DualSense or DualSense Edge, by USB cable or Bluetooth

## Usage

1. Download `CrashSense.exe` from [Releases](../../releases) (no .NET install needed).
2. In Steam, **turn Steam Input off for the game**: Library → Crash Bandicoot N. Sane Trilogy → Properties →
   Controller → *Disable Steam Input*. With Steam Input on, Steam translates the controller to Xbox and the game
   shows Xbox prompts.
3. Connect the DualSense and start `CrashSense.exe`. Leave it open.
4. Start the game.

While it runs:

| | |
|---|---|
| **Mute button** | Pauses / resumes the trigger effects (mic LED on = paused) |
| **Ctrl+C** | Quits; the DualSense is un-hidden and its triggers are freed |

Other commands:

```powershell
CrashSense.exe demo         # try every trigger effect, no game needed
CrashSense.exe --siempre    # run the effects even if the game isn't detected
CrashSense.exe leer 5       # show what the DualSense sends for 5 seconds
CrashSense.exe lista        # list connected DualSense controllers
CrashSense.exe --haptica-siempre  # game audio on the haptic motors all the time (for tuning)
CrashSense.exe haptica tono       # test tone on the left, then right, haptic motor (USB)
CrashSense.exe haptica juego 10   # the game's audio on the haptic motors for 10 seconds
CrashSense.exe haptica sesiones   # which apps are playing sound, and how loud
```

Haptics need Windows 10 2004 or later (process loopback capture) and the controller on a **USB cable**; over
Bluetooth the normal rumble effects are used instead. The game must actually be making sound: some setups mute it
while its window is in the background.

## Settings

Created on first run at `%APPDATA%\CrashSense\settings.json` (keys are in Spanish). Restart CrashSense after editing.

| Key | Default | Meaning |
|---|---|---|
| `procesosDelJuego` | `["CrashBandicootNSaneTrilogy"]` | Process names that count as "the game is open" |
| `soloConElJuegoAbierto` | `true` | Trigger effects only while the game is open |
| `ocultarDualSense` | `true` | Hide the real DualSense with HidHide |
| `intensidadVibracion` | `100` | Rumble strength, 0–100 % |
| `gatillosConGolpes` | `true` | Triggers buzz when the game rumbles |
| `umbralGolpe` | `15` | Minimum rumble (%) that reaches the triggers |
| `duracionGolpeMs` | `300` | How long the buzz takes to fade |
| `frecuenciaGolpeFuerteHz` / `frecuenciaGolpeSuaveHz` | `30` / `90` | Buzz frequency for heavy / light rumble |
| `accionL2` | `Girar` | What L2 does: `Girar` (spin, □), `Agacharse` (crouch/slide, ○), `Saltar` (jump, ✕) or `Original` |
| `accionR2` | `Agacharse` | What R2 does (same options) |
| `umbralGatilloPorcentaje` | `55` | How far (%) a trigger must be pressed for its action to count |
| `gatilloL2` | `Arma` 3→5, strength 6 | Rest effect of L2: a click where the spin fires (see below) |
| `gatilloR2` | `Resistencia` from 2, strength 4 | Rest effect of R2: firm resistance |
| `colorBarra` | `#FF5A00` | Lightbar colour |
| `usarColorDelJuego` | `true` | Use the game's colour if it sends one |
| `destelloConGolpes` | `true` | Lightbar flashes towards white on hits |
| `leerMemoriaDelJuego` | `true` | Read fruit, crates, lives and masks from the game (read-only) |
| `efectosDelJuego` | `true` | Effects for each fruit, crate, life and mask |
| `punteros` | see below | Pointer paths to `frutas`, `vidas`, `cajas`, `mascaras`, `invencible` |
| `hapticaInvencible` | `true` | Play the game's audio on the haptic motors while invincible (USB only) |
| `hapticaGanancia` | `3.0` | Haptics strength (game audio × this) |
| `hapticaFiltroHz` | `800` | Only sound below this reaches the motors: lower = more thump, higher = more buzz |

`hapticaGanancia` and `hapticaFiltroHz` are re-read every second while CrashSense runs, so they can be tuned while
playing.

Rest effect (`gatilloL2` / `gatilloR2`): `modo` is `Libre` (free), `Resistencia` (constant resistance),
`Arma` (gun trigger that clicks between `desde` and `hasta`) or `Vibracion`. `desde` is the zone where it starts
(0 = released, 9 = fully pressed), `fuerza` goes from 1 to 8.

**Crash 3 note:** in Warped, R2 is the Crash Dash (once unlocked) and L2 + ○ fires the Fruit Bazooka. A trigger with
an action no longer reaches the game as a trigger, so set `accionR2` / `accionL2` to `Original` when you want those
moves back.

**Pointer paths** (`punteros`) are written `exe+<module offset>,<offset>,…,<final offset>` in hex, in the order
they are applied (Cheat Engine lists them bottom-up). Defaults:

| Counter | Path |
|---|---|
| `frutas` | `exe+1A69A98,18,70,B48` |
| `vidas` | `exe+1AA27C8,10` |
| `cajas` | `exe+1A877A0,70,60,D38` |
| `mascaras` | `exe+1A69A98,30,1B8` (moved 0x28 bytes in the Nov 2026 update) |
| `invencible` | `exe+1A69A98,78,A0,38` (1 while Aku Aku's invincibility runs) |

`CrashSense.exe memoria estado 30` prints the live counters and every event for 30 seconds, to check them with the
game open. `CrashSense.exe memoria` also has value scans (`buscar`, `filtrar`), pattern search, `vigilar` and
`ver` for finding new paths after a game update.

## Building

```powershell
dotnet test
dotnet run --project src/CrashSense -- demo
dotnet publish src/CrashSense -c Release -o publish
```

Needs the .NET 10 SDK. `publish` produces a single self-contained `CrashSense.exe`.

| Project | |
|---|---|
| `src/CrashSense.Core` | DualSense protocol, virtual DualShock 4, HidHide, feedback engine, settings |
| `src/CrashSense` | Console app |
| `tests/CrashSense.Tests` | Protocol and engine tests |

## Credits

- DualSense report layout: the Linux kernel's `hid-playstation` driver.
- Adaptive trigger encodings: Nielk1's reverse-engineered *TriggerEffectGenerator*.
- [ViGEm](https://github.com/nefarius/ViGEmBus) and [HidHide](https://github.com/nefarius/HidHide) by Nefarius.
- [HidSharp](https://www.zer7.com/software/hidsharp).
- Game counter pointer paths: the *Crash Bandicoot N. Sane Trilogy Cheat Table* by tentaclelad
  ([FearLessRevolution](https://fearlessrevolution.com/viewtopic.php?t=32930)). The table itself is not included.

Not affiliated with Sony, Activision or Toys for Bob. Crash Bandicoot and DualSense are trademarks of their owners.
MIT licensed.

---

## En español

CrashSense agrega soporte de **DualSense (mando de PS5)** a **Crash Bandicoot N. Sane Trilogy** en PC:
iconos de PlayStation, **un mando que reacciona a lo que pasa en el juego** (cada fruta, caja, vida y máscara de
Aku Aku tiene su vibración, su efecto en los gatillos y su destello de luz), L2 y R2 con acciones útiles, y la
barra de luz naranja Crash.
Funciona por USB y Bluetooth, y no necesita DS4Windows, DSX ni Steam Input.

**Cómo funciona:** el juego solo reconoce el DualShock 4 original. CrashSense convierte tu DualSense en un DS4
virtual (con ViGEm), escucha la vibración que manda el juego y la transforma en efectos de los gatillos, vibración
y destellos de luz en el DualSense. HidHide oculta el DualSense real para que el juego no vea dos controles.
Además lee de la memoria del juego (solo lectura, nunca la modifica) las frutas, cajas, vidas y máscaras para
saber qué acaba de pasar.

**Necesitas:** Windows 10/11 de 64 bits, [ViGEm Bus](https://github.com/nefarius/ViGEmBus/releases) (obligatorio) y
[HidHide](https://github.com/nefarius/HidHide/releases) (recomendado).

**Uso:**

1. Descarga `CrashSense.exe` desde [Releases](../../releases). No hace falta instalar .NET.
2. En Steam, **desactiva Steam Input para el juego**: Biblioteca → Crash Bandicoot N. Sane Trilogy → Propiedades →
   Control → *Desactivar Steam Input*. Si queda activo, Steam lo convierte en mando de Xbox y salen iconos de Xbox.
3. Conecta el DualSense y abre `CrashSense.exe`. Déjalo abierto.
4. Abre el juego.

- **L2 = girar** (con un "clic" justo donde sale el giro) y **R2 = agacharse / deslizarse / caer en plancha**
  (con resistencia firme). Los botones normales siguen funcionando. En Crash 3, si quieres la carrera rápida (R2) o
  la bazooka (L2 + ○), pon `accionR2` / `accionL2` en `Original` en los ajustes.
- **Botón de micrófono:** pausa o reanuda los gatillos (luz del micrófono encendida = en pausa).
- **Ctrl+C:** cierra CrashSense, vuelve a mostrar el DualSense y libera los gatillos.
- **Las luces bajo el panel táctil** muestran las máscaras de Aku Aku que llevas; con 3 (invencible) la barra
  brilla dorada.
- **Háptica HD con la invencibilidad (por cable USB):** mientras Aku Aku te hace invencible, los motores del
  DualSense reproducen el sonido del propio juego (la música de la invencibilidad, los golpes, las cajas), como en
  los juegos de PS5. La fuerza (`hapticaGanancia`) y el filtro (`hapticaFiltroHz`) se pueden cambiar en vivo.
- `CrashSense.exe demo` prueba todos los efectos sin abrir el juego.
- `CrashSense.exe memoria estado 30` muestra en vivo frutas, cajas, vidas y máscaras durante 30 segundos.

Los ajustes están en `%APPDATA%\CrashSense\settings.json` (la tabla de arriba explica cada uno). Reinicia CrashSense
después de cambiarlos.

**Estado:** experimental. El protocolo del DualSense y los efectos están probados; el comportamiento dentro del
juego todavía se está afinando. Los reportes y sugerencias son bienvenidos.
