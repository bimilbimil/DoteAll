<img src="doteall.png" width="64" align="right" alt="Dote All icon">

# Dote All

A Dalamud plugin for FFXIV. Keep a list of the people you always want to dote on, and when you're about to leave a venue, run **`/doteall`**. Dote All finds everyone from your list who is nearby, then targets and `/dote`s them one after the other.

## Features

- **One command:** `/doteall` dotes on every enabled list member who is nearby, closest first, with a configurable delay between each dote.
- **Easy to build your list:**
  - Right-click a player (in the world, chat log, party list, friend list, linkshells and so on) and choose **Add to Dote All**.
  - Use the **Add current target** or **Add focus target** buttons in the window.
  - Or type `/doteall add First Last@World`.
- **See who's here:** the window shows who on your list is nearby and how far away they are, plus when you last doted on each person.
- **Server info bar:** shows `Dote: N` when people from your list are nearby. Click it to dote on all of them.
- **Per-person toggle:** keep someone on the list but skip them for now.
- **Polite by default:** your previous target is restored when the run finishes. An optional *motion only* mode skips the "You dote on…" chat message.

## Requirements

- XIVLauncher / XIV on Mac with Dalamud (API 15)
- The **/dote** emote unlocked on your character

## Installation

1. In game, open `/xlsettings`, then **Experimental**.
2. Under **Custom Plugin Repositories**, add:
   ```
   https://raw.githubusercontent.com/bimilbimil/DoteAll/main/repo.json
   ```
3. Click **Save**, open `/xlplugins`, search for **Dote All**, and install it.

## Commands

| Command | What it does |
|---|---|
| `/doteall` | Dote on everyone from your list who is nearby |
| `/doteall add` | Add your current target |
| `/doteall add focus` | Add your focus target |
| `/doteall add First Last@World` | Add someone by name. The world is optional: without it, anyone with that name matches. `First Last World` and `First Last @ World` also work. |
| `/doteall remove First Last[@World]` | Remove someone |
| `/doteall list` | Print your list in chat |
| `/doteall stop` | Stop a run in progress |
| `/doteall config` | Open the Dote All window |

## Usage

1. Add the people you always want to dote on, using any of the methods above.
2. Before you leave, type `/doteall` (or click the **Dote All** button or the server info bar entry).
3. A summary of who was doted on, and who couldn't be reached, is printed to chat when the run finishes.

### Settings

- **Delay between dotes** (1–10 s, default 2.5 s): time for each animation to play before moving to the next person.
- **Motion only:** uses `/dote motion`, so no chat log message.
- **Restore my previous target afterwards**
- **Show "Add to Dote All" in right-click menus**
- **Show nearby count in the server info bar**

## Notes

- Dote All only acts when you run it. It dotes each person once per run, and never triggers by itself, repeats, or loops.
- It won't run in combat, in duties, or in PvP. It stops automatically if you change zones or a cutscene starts.
- Only names and home worlds are stored. No content IDs or other identifiers are saved.

## Building

```bash
make build                       # build and copy to the dev plugins folder
make package RELEASE_TAG=v1.0.0  # bump version in all manifests and zip to dist/
```
