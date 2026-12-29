# 16 — Ideas for later

Noted on 2026-12-30, after studying two community tools: [Spooner Systems](https://systems.citizenspooner.com)
and [CommandGlass](https://robertogeek.com/CommandGlass/en/). Nothing here is started. The order is
the suggested one.

| # | Idea | What it takes |
|---|---|---|
| 1 | **Spoken alerts.** Optimus speaks up on its own: missile, shields down, hull critical, out of oxygen, low fuel | The most useful one, and Optimus can already speak. Each alert can be switched off |
| 2 | **Spoken questions.** “How much fuel?”, “When do we arrive?”, “Where are we?”, “What is my contract?” | Neither tool does it. The game already sends the data |
| 3 | **More readings in the Cockpit and on the Stream Deck.** Fuel, jump time left, health, oxygen | Extends the ship panel and the “Ship status” key |
| 4 | **A page for tablets** | Optimus must open up to the home network, with secure pairing |
| 5 | **Mining by voice.** Say the scan number, hear the mineral | The mineral data must first be extracted from the game |
| 6 | **Shop by voice.** “Where can I buy a P4-AR?” | The Shop tab exists; this is a spoken question on top of it |
| 7 | **3D map** of Stanton, Pyro and Nyx: places, services, current jump | Positions and rotation from [VerseTime](https://github.com/dydrmr/VerseTime) (GPL-3.0, to be credited). The game gives place names, never exact coordinates |
| 8 | **Ship silhouette** with its shields and hull state | Drawn by us: the game's 3D models belong to CIG and stay out of this repository |

## Limits that apply to all of them

- **An alert never presses a key.** CIG's licence allows a display to follow telemetry, never a
  gameplay action. Optimus may say “missile!”; it may not launch the decoys by itself.
- **Telemetry stays on the pilot's machine** and its local peripherals.
- **Telemetry stays optional.** With it off, Optimus behaves exactly as before.
- **No code or file taken from either tool**: their licences forbid it.
