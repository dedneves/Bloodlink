# BLOODLINK

**Steam co-op for ULTRAKILL · 2–4 players**

Take on the campaign, build combat encounters in Sandbox, or survive Cyber Grind with your friends.

[![Watch the BLOODLINK co-op gameplay trailer](https://i.ytimg.com/vi/_t73rRwCcNM/hqdefault.jpg)](https://youtu.be/_t73rRwCcNM?si=SB2IpdzhR_WZSfsl)

[Watch the trailer](https://youtu.be/_t73rRwCcNM?si=SB2IpdzhR_WZSfsl) · [GitHub and test builds](https://github.com/dedneves/Bloodlink) · [Report an issue](https://github.com/dedneves/Bloodlink/issues)

## Play together

| Mode | What you can play |
| --- | --- |
| **Campaign** | Fight through the campaign together with shared combat, checkpoints, doors and supported world interactions. |
| **Sandbox** | Open the built-in `uk_construct` map and fight together. The host uses the native Sandbox Arm to spawn enemies. Full prop editing and custom save import are outside the current co-op support. |
| **Cyber Grind** | Survive waves on the game's built-in arena patterns. The host starts the arena, selects each wave's pattern and controls the enemy roster. Custom patterns and solo leaderboard submissions are outside co-op support. |
| **Museum Chess** | Choose **CHESS** under **GAME MODE** to play against another player at the Museum terminal. |

For the **Campaign**, choose **NORMAL** to spectate after death and return when a teammate reaches a checkpoint. If everyone dies, the party restarts from the last checkpoint, or from the start if none was reached. In **CHAOS**, you can use **R** or **RESPAWN** to return individually.

## Install and join

1. Install **BLOODLINK** from your Thunderstore mod manager. It installs the required **BepInExPack** dependency.
2. Launch ULTRAKILL through your mod profile with Steam online. Everyone needs **BLOODLINK 0.156.0 (protocol 106)** for this release.
3. As host, open **BLOODLINK → HOST**, select **DESTINATION** and choose **CAMPAIGN**, **SANDBOX**, or **CYBER GRIND**. Click **HOST** to create the room and share the room code.
4. As a guest, open **BLOODLINK → JOIN**, then pick the lobby or select **JOIN VIA CODE**.
5. The host presses **START**. If the readiness screen appears, select **READY**. In **Cyber Grind**, the host enters the arena first to start the first wave.

**Manual install** · With the game closed, install BepInExPack **5.4.2305**, then copy the package's `BepInEx/plugins/ULTRAKILL.Bloodlink.dll` into your game's `BepInEx/plugins` folder. Use one copy of the Bloodlink DLL per profile.

## Features

- **Steam rooms** with a lobby browser, public and private rooms, room codes and optional passwords.
- **Shared combat and progression** with configurable friendly fire, party recovery, checkpoint respawns and spectator view.
- **3D co-op HUD** with teammate health, Steam avatars and next-level information where the map has a supported exit.
- **Voice and text chat** with push-to-talk or open microphone, input-device selection, per-player volume, proximity effects and distinct BLOODLINK system messages.
- **V1 customization** with armor, accent and light colors and a rotating preview.
- **Cinematic tools** with live free camera, optional session recording and replay POVs.

## Default controls

| Key | Action |
| --- | --- |
| **F7** | Open the BLOODLINK menu. |
| **Enter** | Open room chat. Press again while typing to send. |
| **Esc** | Cancel a chat draft or exit the live cinematic camera. |
| **V** | Push to talk. Enable **Open Microphone** in voice settings for hands-free chat. |
| **G** | Place a temporary team marker at your aim. |
| **[ / ]** | Switch the teammate you spectate. The panel arrows do the same. |
| **R** | Respawn individually in **CHAOS**. |
| **F6** | Toggle the live cinematic camera. |
| **F8** | Start or stop replay recording. |

The menu, chat and voice bindings can be changed in the mod settings.

## Chat commands

Open chat with **Enter**, type a command beginning with `/` and press **Enter** to send. Cheats require an active, ready session map. Only the host can grant clients permission.

| Command | Action |
| --- | --- |
| `/help` or `/ajuda` | Show the available commands. |
| `/cheats on` or `/cheats off` | Host only. Grant or revoke client cheat permissions. |
| `/open doors`, `/abrir portas`, `/opendoors` | Force doors in the nearby room open, including skull and key locks. |
| `/godmode [on/off]` or `/god [on/off]` | Toggle or set invincibility. |
| `/noclip [on/off]` | Toggle or set movement through geometry. |
| `/fly [on/off]` or `/voar [on/off]` | Toggle or set flight. |
| `/heal` or `/curar` | Restore your health. |
| `/killall` or `/matartodos` | Kill non-boss enemies within 80 metres. |

For toggles, omit `on/off` to switch the current state. Using cheats can mark the run as cheated. Force-opening doors can bypass encounter and puzzle gates.

## Replays and camera

Select **REPLAYS** to open a recording. Files are stored in `BepInEx/config/BloodlinkReplays`. Replay records game events for playback inside ULTRAKILL. Voice chat is excluded.

| Key | Playback action |
| --- | --- |
| **Tab** | Cycle through recorded player POVs. |
| **F** | Switch to free camera. |
| **Enter / Esc** | Toggle the cursor for the timeline and playback controls. |
| **Space** | Play or pause while the pointer is captured. |
| **WASD**, **Q / E**, **Z / X** | Move, descend or ascend, and roll in free camera. |
| **Mouse wheel**, **Shift / Ctrl** | Change the camera FOV or movement speed. |
| **F10** | Hide the replay interface. |

Replays include shots, projectiles, explosions, breakables, gibs and the blood left on walls. Red marks on the timeline show player deaths.

**Replay is experimental.** Long recordings and **Full FX** capture can be costly to record and load. Older recordings may lack newer world events, weapon effects or HUD tracks.

## Help and credits

If the mod fails to load or a session breaks, include the version, map, what happened, and the relevant part of `BepInEx/LogOutput.log` from both host and client when possible. [Open a GitHub issue](https://github.com/dedneves/Bloodlink/issues)

**PT-BR** · Você pode mudar o idioma para português em **OPTIONS**. Em **HOST → DESTINO**, selecione **SANDBOX** ou **CYBER GRIND**, crie a sala e compartilhe o código. Para reportar um bug, envie a versão, a fase e o log do host e do cliente.

**dedneves** · BLOODLINK project  
**JONES BRAVO** · Special thanks and community credit  
**ULTRAKILL team** · Original game

BLOODLINK is an unofficial community mod. See the [changelog](CHANGELOG.md) for release details.
