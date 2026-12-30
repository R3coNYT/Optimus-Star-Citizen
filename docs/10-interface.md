# PHASE 9 — Interface

## 10.1 Design principles

- **Avionics that read, not avionics that decorate.** A very dark background (`#05070f`), an
  accent colour per copilot, condensed typefaces for headings (Chakra Petch / Rajdhani) and a
  neutral grotesque for body text (Inter). Effects (scanlines, glow) capped at 8% opacity and
  **switchable off**.
- **One colour code, everywhere**: green = nominal, amber = degraded, red = error, cyan =
  information/action, yellow = simulation active.
- **Every displayed error carries its own fix button.**
- **The status bar is permanent**: microphone, STT, TTS, LLM, game, simulation, kill switch —
  visible from any screen.
- **Controlled density**: Jean-Bot's page shows 600 commands; ours must show as many without
  becoming unreadable (compact cards + list mode + HUD mode).

---

## 10.2 Navigation

```
┌────────────────────────────────────────────────────────────────────────────────┐
│  OPTIMUS  ▸ Command Center           ● SYSTEM ONLINE   ⏻ KILL SWITCH  [ – □ × ]│
├──────────────┬─────────────────────────────────────────────────────────────────┤
│ ▸ DASHBOARD  │                                                                 │
│   COMMANDS   │                                                                 │
│   KEYBINDS   │                        content area                             │
│   COPILOTS   │                                                                 │
│   PERSONALITY│                                                                 │
│   VOICE      │                                                                 │
│   AI         │                                                                 │
│   PROFILES   │                                                                 │
│   DISCORD    │                                                                 │
│   PLUGINS    │                                                                 │
│   LOGS       │                                                                 │
│   SETTINGS   │                                                                 │
├──────────────┴─────────────────────────────────────────────────────────────────┤
│ MIC ●  STT ●  TTS ●  LLM ○  SC ●  SIM ○         last: "open the doors"  585ms  │
└────────────────────────────────────────────────────────────────────────────────┘
```

---

## 10.3 Screen by screen

### 1. DASHBOARD — *the state of the system in two seconds*

```
┌ SYSTEM ────────────┐┌ COPILOT ────────────┐┌ STAR CITIZEN ──────┐
│ ● ONLINE           ││   ┌───┐             ││ ● DETECTED  4.9.1  │
│ uptime 01:42:07    ││   │ ⬡ │  OPTIMUS    ││ ○ foreground: NO   │
│ mode: LOCAL        ││   └───┘  military   ││ profile: Default   │
│ simulation: OFF    ││ voice Denise · fr-FR││ 312 binds · 4 free │
└────────────────────┘└─────────────────────┘└────────────────────┘
┌ VOICE ─────────────────────────┐┌ PERFORMANCE ───────────────────┐
│ mic    Realtek Array  ▇▇▇▅▂    ││ average latency  612 ms        │
│ mode   push-to-talk (F10)      ││ p95              940 ms        │
│ STT    whisper-small ● ready   ││ commands/hour     47           │
│ TTS    OneCore ● ready         ││ success rate     96.2%         │
│ LLM    ○ disabled              ││ failures 24 h      3           │
└────────────────────────────────┘└────────────────────────────────┘
┌ LAST COMMAND ──────────────────────────────────────────────────────┐
│ 21:42:15  “optimus open the doors”                                 │
│ → ship.doors.toggle (1.00)  → L  → SUCCESS  585 ms   [ see trace ] │
└────────────────────────────────────────────────────────────────────┘
┌ ACTIVITY ──────────────────────────────────────────────────────────┐
│ 21:42:15 ✓ open the doors        21:41:02 ✓ combat mode            │
│ 21:40:47 ✗ “scanning on”  → no shortcut            [ configure ]   │
└────────────────────────────────────────────────────────────────────┘
```

Every pill is **clickable** and leads to the matching settings screen. A yellow “SIMULATION
ACTIVE” banner crosses the screen while simulation mode is on — impossible to forget.

**The ship, when telemetry is on.** A top-down figure, nose up, sits beside the readings: shields face
by face (one bubble, two halves or four quadrants, as the game reports them), hull colour, engines,
weapons, lights, landing gear, open doors. Lit warning lamps and an incoming missile come first in
the readings.

- **One colour for the whole hull**, because the game gives one figure for it. Which wing is damaged is
  not reported, so it is not drawn.
- **Six families, not two hundred models**: fighter, multirole, hauler, large, ground, bike. All drawn
  for Optimus; the game's models belong to CIG. An unknown ship gets the multirole figure.
- Hydrogen, jump fuel and, during a jump, the time to arrival. Pilot health and oxygen stay on foot.
- Too narrow a window hides the figure, never the readings. Telemetry off, nothing of this exists.

**Spoken alerts, when telemetry is on.** Optimus speaks up on its own for six dangers, most urgent first:
incoming missile, shields at zero, hull below 30%, oxygen below 50%, hydrogen at 20%, quantum fuel at
20%. Each has its own checkbox in the settings.

- **An alert speaks, it never presses a key.** CIG's licence allows no more.
- **No alert may sound like a command**, because the microphone hears the speakers. “Shields down” would
  toggle the shields and “quantum fuel” would engage the jump, hence “Protection lost” and “Jump fuel
  low”. A test compares every alert with the whole catalogue.
- **Said once**, then silent until the danger has really passed. Shields the game switches off for
  navigation are not a loss.
- A missile cuts off whatever Optimus is saying. An alert that waited more than eight seconds is dropped.

**Spoken questions, when telemetry is on.** “How much fuel?”, “When do we arrive?”, “Where are we?”,
“What is my contract?”, and the system report, which now gives measured figures. They are ordinary
commands that press nothing, so they also work from the local API.

- **What the game does not say, Optimus says it does not know.** Telemetry off, it says so; the system
  report alone keeps its written replies, as before.
- **Its own voice is not an order.** Place and contract names come from the game, so nobody chooses the
  words. Heard back through the microphone within two seconds, they are ignored.

### 2. COMMANDS — *the catalogue (a direct answer to `commandes.php`)*

```
COMMAND DATABASE                          312 commands · 47 favourites
[ 🔍 search…                        ]  [ ★ favourites ] [ ⊞ grid | ☰ list | ▤ HUD ]
[All][Ship][Combat][Navigation][Quantum][Mining][Salvage][Scanning][FPS][Social][Lore]…

┌──────────────────────────────┐ ┌──────────────────────────────┐
│ Open / close the doors     ★ │ │ Combat mode               ★  │
│ ship · action                │ │ combat · macro (5 steps)     │
│ “open the doors” +5          │ │ “combat mode” +2             │
│ ⌨  L                         │ │ ⌨  sequence                  │
│ used 42×      ⌀ 590 ms       │ │ used 12×      ⌀ 1,240 ms     │
│ [ ▶ test ] [ ✎ edit ]        │ │ [ ▶ test ] [ ✎ edit ]        │
└──────────────────────────────┘ └──────────────────────────────┘
```

Deliberately taken from Jean-Bot: search with a **strict word mode** (a query ending in a space),
category filters, favourites, a compact HUD mode, a “flight sheet” export.
Added: search **by spoken phrase and by key**, real usage statistics, one-click testing, and a
“no shortcut” badge impossible to miss.

### 3. KEYBINDS — *the strategic screen*

```
KEYBIND MANAGER          profile: [ Default ▾ ]  [ import from SC ] [ export ] [ reset ]
source: defaults-4.9.json ⊕ layout_Keybinds_1_exported.xml (23/08 21:10)   [ resync ]
[ 🔍 action or key… ]   ☐ unassigned only   ☐ conflicts only

ACTION                              ACTIONMAP              KEY            STATE
Open/close the doors                spaceship_general      L              default
Ship power                          spaceship_general      R              default
Quantum drive                       spaceship_movement     B              default
Next target — hostile               spaceship_targeting    ALT + T        modified
Eject                               spaceship_general      RALT + Y ⚠     double tap
Scan mode                           spaceship_scanning     —  unassigned  ⚠
Self destruct                       spaceship_general      BACKSPACE (1.5 s) dangerous 🔒

┌ CONFLICT ─────────────────────────────────────────────────────────┐
│ ⚠ “L” is assigned to: Open the doors  AND  Landing gear (LN mode) │
│   Different actionmaps → fine in SC, but Optimus needs to know    │
│   the active mode. [ define the mode rule ] [ ignore ]            │
└───────────────────────────────────────────────────────────────────┘

┌ CAPTURE ──────────────────────────────────────────────────────────┐
│ Press a key…                       detected: CTRL + ALT + F       │
│ mode: ( ) tap  (•) hold 300 ms  ( ) double tap                    │
│ [ Save ]  [ Clear the binding ]  [ Cancel ]                       │
└───────────────────────────────────────────────────────────────────┘
```

### 4. COPILOTS

A gallery of cards (avatar, colour, language, voice, number of active commands, an “active”
badge). Actions: **Activate · Edit · Duplicate · Export (.optcopilot) · Delete**.
A tabbed editor: *Identity · Voice · Character · Abilities · Allowed commands · AI*.

### 5. PERSONALITY — *the screen that sells the product*

```
CHARACTER — Optimus                             [ ⟲ reset ] [ 🔊 preview ]
Formality    ▓▓▓▓▓▓▓▓░░ 80     Humour      ▓▓▓▓░░░░░░ 40
Verbosity    ▓▓▓░░░░░░░ 30     Sarcasm     ▓▓░░░░░░░░ 25
Calm         ▓▓▓▓▓▓▓▓▓░ 90     Warmth      ▓▓▓▓░░░░░░ 45
Confidence   ▓▓▓▓▓▓▓▓▓░ 85     Aggression  ▓░░░░░░░░░ 10
Style  ☑ military ☑ sci-fi ☑ immersive ☑ technical
Address [ commander, captain ]   Forbidden [ lol, lmao, as an AI ]

┌ LIVE PREVIEW ─────────────────────────────────────────────────────┐
│ quantum success  “Trajectory computed. Hold on, commander.”        │
│                                                    [ ▶ listen ]   │
│ failure          “Negative. No shortcut configured.”              │
│ unknown          “That instruction is not in my protocols.”       │
└───────────────────────────────────────────────────────────────────┘
RULES  combat_active → short replies   ·   failure → explain the cause      [ + ]
```

The preview recomputes **on every slider movement**: that is what makes the traits tangible.

### 6. VOICE — devices, an input meter, the listening mode, PTT, VAD thresholds, STT/TTS
providers, model management (download, size, benchmark), a “speak now” test showing the
transcript and the time taken.

### 7. AI — enabling the LLM (**off by default, with an explanatory box**: what is sent, to whom,
at what cost), provider, fast and reasoning models, escalation threshold, monthly budget, a token
counter, a “handle everything locally” button.

### 8. PROFILES — user profiles (language, wake word, PTT, preferred copilot, associated binding
profile), import/export, automatic backups and restore.

### 9. DISCORD — bot status, mode (local/relay), pairing by one-time code, a table of linked users
with their permissions (checkboxes), which events get notified, and a log of the commands received
from Discord.

### 10. PLUGINS — the list, enabling, the permissions requested (shown explicitly), SDK version,
the commands contributed, the install folder, hot reload.

### 11. LOGS — a real-time view filterable by level, component and trace, a **PIPELINE TRACE** mode
(see `docs/09`), and an incident export (JSON + logs + anonymised config) for support.

### 12. SETTINGS — start with Windows, minimise to the notification area, global shortcuts,
**simulation mode**, whether game focus is required, theme, interface language, the SC
installation path, updates, reset.

---

### 13. SHOP — *what does it cost, and where do I buy it?*

A search over items, ships to buy or rent, and commodities. On the left, the matches with their
lowest price; on the right, every shop that sells or buys back the chosen article, cheapest first,
with the age of each report (highlighted past 30 days).

- **Consulting only.** Nothing here touches the game or the keyboard.
- **Nothing is downloaded until the pilot clicks.** The lists then live in
  `%APPDATA%\Optimus\shop\catalog.json` and work offline. The daily update is off by default, and
  runs when the tab opens, never at startup.
- **An outage never costs the prices already loaded.**
- **Favourites**: a star on each article, and a box that shows only those, each with the place where it
  is cheapest. They live in `%APPDATA%\Optimus\shop\favorites.json`, survive price updates, and an
  article no longer sold stays listed without a price.
- **Forgiving search**: hyphens, accents and word order do not matter (“p4 ar” finds “P4-AR”).

Source: the public lists of [UEX](https://uexcorp.space/api/documentation/), reported by players, no
key required.

**By voice.** “Where can I buy a P4-AR?”, “Where can I sell gold?”. Optimus gives the full name, the
best price, the shop, how many others there are, and the price's age past 30 days. Everything is read
on this PC; if no price was ever loaded, it says so and downloads nothing.

- The microphone expects about 1,500 names, not all 3,200: no clothing, food, liveries or decorations
  (unless starred), and armour is asked for without its colour. A typed question searches everything.
- **English names misheard.** Measured on 2026-12-30 with synthetic voices, about three names out of
  four are right. The answer always repeats the name, so a mistake can be heard (D88).

### 14. MAP — *where is it, is it daylight there, and where am I?*

A system in 3D, or one planet or moon up close with its places. Drag to turn, wheel to zoom,
double-click to get closer or step back; the search on the right goes to any place.

- **Consulting only.** Choosing a place sets no marker in the game and presses no key.
- **Directions are true, sizes are not.** At real scale a planet would be thinner than a pixel, so
  bodies are enlarged and moons brought closer. The distances written in figures are the real ones.
- **Day and night come from the clock, not from the game**: planets have turned at a constant speed
  since a fixed date, the same on every server.
- **Works with telemetry off.** With it on, the player's place and the current quantum jump appear.
  The game gives names, never coordinates; a name the map does not know falls back to the planet
  around it, never to a guessed neighbour. This position is displayed and goes nowhere else.
- **Nothing moves on its own**: the view redraws on a gesture, and the sun every 15 seconds while the
  tab is open. Closed, it costs nothing next to a running game.
- The surfaces are painted by Optimus from one tint. No artwork from the game.
- Shops known at the chosen place are listed when the Shop tab's prices have been loaded.

Source: [VerseTime](https://github.com/dydrmr/VerseTime) (GPL-3.0) for Stanton, Pyro and the day/night
method; a few names and positions, Nyx above all, read in the game data published by the
[Star Citizen Wiki](https://github.com/StarCitizenWiki/scunpacked-data). `tools/build-starmap.py`
rebuilds `data/starmap/starmap.json`. Nobody has recorded how Nyx I turns: no day or night there.

### 15. TABLET PAGE — *Optimus under a finger, away from the keyboard*

Opened from Settings, off by default, and paired once with a code. In the tablet's own browser:

- **Commands**: one large button per command that has a key, grouped as in the catalogue. Dangerous
  commands have none, even through a macro. A refusal says why (“Star Citizen is not in front”).
- **Favourites**: the Shop's starred articles with the cheapest places, from the prices already on the PC.
- **Ship**: the Cockpit's readings, only if its separate box is ticked and telemetry is on. The
  buttons of switched-on systems then light up.
- **Emergency stop**, always visible. It is lifted on the PC only.

How it is protected: `docs/12`, 12.1 bis.

### 16. EMERGENCY SHORTCUT — *stop without leaving the game*

`Ctrl+Alt+Pause`, active as long as Optimus runs, game in front included. It cuts the running macro,
refuses what was waiting, and Optimus says “Emergency stop”. Pressing it again changes nothing: it is
lifted from the window, the tray or the Stream Deck. The button's tooltip recalls it.

**Settings › Emergency stop shortcut** changes it at once, for keyboards with no Pause key. It takes
Ctrl or Alt with another key, and refuses a combination the game already uses: Optimus sees the keys
it sends, and would stop itself.

### 17. MINING BY VOICE — *what is this rock?*

“Signature 17 200” → “17200: Ice, 4 rocks.” Each mineral has its own scan number, multiplied by the
number of rocks in the cluster. When two minerals fit, Optimus prefers the cluster size the game
really spawns, or names both. Gems share one number per way of mining them, so it cannot say which.
“Scan” is not an opening word: read the French way, Windows takes it for the “scanner” command.

`data/mining/signatures.json` is rebuilt by `tools/build-mining.py` from the game data published by
the [Star Citizen Wiki](https://github.com/StarCitizenWiki/scunpacked-data) (game 5.0). Numbers can
change with a game update.

---

## 10.4 First run (a wizard, ≤ 5 steps)

```
1. Welcome         →  interface language · pilot name
2. Microphone      →  device · level test · PTT (F10 by default)
3. Star Citizen    →  automatic path detection · keybind import
                      “312 actions imported, 4 without a binding”
4. Copilot         →  Optimus (voice, spoken preview, 3 quick sliders)
5. Try it          →  SIMULATION MODE FORCED: say “Optimus, open the doors”
                      the full trace is shown, then [ enable for real ]
```

Step 5 running in simulation is deliberate: the user sees the system work **before** anything
touches their keyboard. That is the best possible argument for trust in an application asking for
the right to press keys.

---

## 10.5 Notification area and compact mode

- Notification icon: state shown by colour, with a context menu (enable/disable the microphone,
  simulation, kill switch, open, quit).
- **Compact mode**: a small window (~360 × 120), always on top, showing the listening state, the
  last command and the kill switch button — for a second screen or a cockpit.
- **HUD/overlay mode** (V2): a transparent in-game overlay.
