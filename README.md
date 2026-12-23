# BLOODLINK

### BLOOD IS FUEL. BRING YOUR FRIENDS.

**Steam co-op for ULTRAKILL**, with shared combat, voice chat and a HUD built from the game's own visual language.

Host a room, invite your friends and take on the campaign together. BLOODLINK adds multiplayer features while keeping ULTRAKILL's fast combat at the center of the experience.

[![Watch the BLOODLINK trailer](https://i.ytimg.com/vi/_t73rRwCcNM/hqdefault.jpg)](https://youtu.be/_t73rRwCcNM?si=SB2IpdzhR_WZSfsl)

**[WATCH THE TRAILER](https://youtu.be/_t73rRwCcNM?si=SB2IpdzhR_WZSfsl)** · **[GITHUB & TEST BUILDS](https://github.com/dedneves/Bloodlink)** · **[REPORT A BUG](https://github.com/dedneves/Bloodlink/issues)**

---

## Features

- **Steam multiplayer** - host rooms, browse available lobbies or join with a room code.
- **Shared action** - synchronized players, enemies, damage, projectiles, doors, pickups and world interactions.
- **Native-style 3D HUD** - teammate names and health, plus a next-map panel with level information and an official preview when available.
- **Voice chat** - push-to-talk or open microphone, device selection, individual volume and proximity effects.
- **Room chat** - a pixel-font chat interface with player and system messages.
- **Player customization** - live RGB controls for V1 armor, details and lights, with apply/cancel and a rotating model preview.
- **Replay tools** - record online sessions and watch them offline through player POVs or a free camera.
- **Museum chess** - an additional mode for playing chess with another participant.

## Installation

### With a mod manager

Install BLOODLINK and its listed dependencies through your Thunderstore-compatible mod manager. Launch the game through the same profile as your friends.

### Manually

1. Close ULTRAKILL.
2. Install **BepInExPack 5.4.2305**, as listed in the package dependencies.
3. Extract this package's `BepInEx` folder into your ULTRAKILL installation folder, merging folders when prompted.
4. Check that the plugin is at `BepInEx/plugins/ULTRAKILL.Bloodlink.dll`.
5. Start the game through Steam.

Use one installed copy of the plugin. Remove older duplicate BLOODLINK DLLs from your active mod profile before updating.

## Start playing

**Everyone should use the same BLOODLINK version and compatible mod profiles.** Steam must be running and signed in.

### Host a room

1. Open **BLOODLINK** from the main menu, or press **F7**.
2. Select **HOST** and choose your map and session settings.
3. Create the room and share its room code with your friends.
4. Start the session and use the readiness controls when prompted.

### Join a friend

1. Open **BLOODLINK - JOIN**.
2. Select an available room, or choose **JOIN VIA CODE**.
3. Join the room and follow the readiness prompt.

The next-map display predicts the normal authored exit until the session selects another destination. Secret exits and other confirmed route changes can replace that prediction.

## Co-op modes

Choose the game mode in the host settings before starting the session:

- **NORMAL:** death sends you directly to spectating. **R cannot revive you individually.** The pause-menu restart buttons now request a coordinated party reset. A living teammate activating the next checkpoint revives fallen participants. If the whole party dies, everyone restarts together through the game's native checkpoint reset, rebuilding the checkpoint's rooms, enemies and encounter state. Before the first checkpoint, the level reloads from its beginning.
- **CHAOS:** press **R** or the spectator **RESPAWN** button to revive freely, or keep watching a teammate. Individual revives preserve the current encounter.
- **CHESS:** Museum chess retains its existing rules.

In spectator mode, use **[ / ]** or the previous/next buttons to change the living teammate you follow. The panel shows the teammate's name and health.

Version **0.156.0 uses protocol 106**.

For testing two instances on the same PC, use a **LocalTest** build (`dotnet build -c LocalTest`).
Press **LOCAL HOST** in the first instance and **LOCAL JOIN** in the second,
then select the map and press **Start** on the host.

## Default controls

| Action | Default |
| --- | --- |
| Open the BLOODLINK menu | **F7** |
| Open room chat | **Enter** |
| Send your message / command | **Enter** while typing |
| Cancel a chat draft | **Esc** |
| Push to talk | **V** |
| Place a temporary team marker at your aim | **G** |
| Change the teammate you spectate | **[ / ]** or the panel arrows |
| Respawn individually in CHAOS | **R** or **RESPAWN** |
| Toggle the live cinematic camera | **F6**; **Esc** also exits it |
| Toggle replay recording | **F8** |

Menu, chat and voice bindings can be changed in the relevant settings. Enable **Open Microphone** in the voice options to speak without holding a key.

## Chat commands

Open chat, type a command beginning with `/`, then press Enter. Cheats require a connected session and an active, ready map. Clients need permission from the host; permissions reset when the session ends.

| Command | Action |
| --- | --- |
| `/help` or `/ajuda` | Show the available commands. |
| `/cheats on` | **Host only:** allow clients to request cheats. |
| `/cheats off` | **Host only:** revoke client permissions and turn off granted client cheat modes. |
| `/open doors` | Force nearby room doors open, including key/skull locks. Aliases: `/abrir portas`, `/opendoors`. |
| `/godmode [on/off]` | Toggle invincibility, or set it explicitly. Alias: `/god`. |
| `/noclip [on/off]` | Toggle movement through geometry, or set it explicitly. |
| `/fly [on/off]` | Toggle flight, or set it explicitly. Alias: `/voar`. |
| `/heal` | Restore your health to the session maximum. Alias: `/curar`. |
| `/killall` | Kill nearby **non-boss** enemies within 80 metres. Alias: `/matartodos`. This does not kill every enemy in the whole level. |

For godmode, noclip and fly, omit `on/off` to toggle the current state. Enabling cheats marks the run as cheated through the game's assist system. Noclip and flight replace one another. Force-opening doors can intentionally bypass encounter or puzzle gates; use it when you want that behavior.

Use the in-game controls for checkpoints and regrouping. BLOODLINK system messages report session events and recovery actions in room chat. Friendly fire is controlled by the host's session setting.

## Make it yours

Open **OPTIONS** to adjust player appearance, interface settings and voice preferences. Select the correct microphone before joining a session, and adjust incoming voice volume to suit your setup.

## Replays

Replay recording is optional. Open **REPLAYS** to manage recording and select a saved session. Recordings are stored in:

`BepInEx/config/BloodlinkReplays`

These are replay data files, **not MP4 videos**. Voice chat is not included in the recording.

During playback:

- **Tab** switches to the next recorded player's POV.
- **F** selects free camera.
- **Enter / Esc** toggles the pointer for the replay controls.
- **WASD** moves the free camera; **Q / E** moves down and up.
- **Z / X** rolls the camera; the **mouse wheel** adjusts FOV.
- **Shift / Ctrl** changes free-camera movement speed.
- **Space** pauses or resumes when the pointer is locked.
- **F10** hides the replay interface.

Use the timeline and on-screen controls for seeking and playback speed.

**Replay is experimental.** Capture quality and preparation time depend on the recording and available resources. Older recordings may lack newer world, HUD or motion tracks; missing data cannot be recovered. A recording only contains the players and events that were actually captured. Full FX capture has a higher performance cost.

## Performance diagnostics

BLOODLINK can write a compact CPU timing summary every five seconds while connected. Look for `perf:` in `BepInEx/LogOutput.log`. It includes mod stage timings, frame intervals above 50 ms and managed collection counts. This helps locate stalls; it does not measure GPU time. The setting is `Diagnostics.PerformanceTracing` in the BLOODLINK config.

## Compatibility and troubleshooting

BLOODLINK is in active development. Unusual level mechanisms, combinations of mods and replay presentation may still have issues.

- **The menu does not appear:** check that BepInEx loaded and that there is only one BLOODLINK DLL in the active profile.
- **A friend cannot join:** compare mod versions, confirm that Steam is online and check the room's visibility and code.
- **Voice is silent or distorted:** confirm the selected input device, microphone permissions, push-to-talk/open-microphone setting and individual volume.
- **A replay looks incomplete:** check whether the file predates the feature you are trying to view, and wait for recording to finish saving before opening it.

For a bug report, include the BLOODLINK version, level, host/client role, reproduction steps, other installed mods and the relevant section of `BepInEx/LogOutput.log`. Share logs after checking them for personal information.

## Credits

- **dedneves** — BLOODLINK project.
- **JONES BRAVO** — special thanks and community credit.
- **ULTRAKILL team** — the original game.

## Project and updates

[GitHub repository](https://github.com/dedneves/Bloodlink) - [Report an issue](https://github.com/dedneves/Bloodlink/issues)

Development and test builds may be available on GitHub. Use matching builds across the party.

For release-by-release changes, see [CHANGELOG](thunderstore/CHANGELOG.md).

**Português:** o mod também tem tradução em português nas opções. Para reportar um problema, informe a fase, a versão e quem era host/cliente; envie o `BepInEx/LogOutput.log` dos dois quando possível.

BLOODLINK is an unofficial community mod and is not affiliated with ULTRAKILL's developers or publisher.
