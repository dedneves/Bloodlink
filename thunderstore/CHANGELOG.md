# Changelog

## 0.156.0

### Interface

- **The classic terminal menu is back:** the home card with HOST, JOIN, OPTIONS and REPLAYS, its dialogs, the player cards and the level sync window look like they did in 0.154.0. It replaces the menu introduced in 0.155.0.
- **The room chat and the notices inside a level** have their 0.154.0 look again too: spectator card, teammate and marker boxes at the screen edge, recording and free camera lines, hit marker and level-change glitch. They are still drawn the lighter way, so a text costs time only when it changes. The recording line now sits below the teammate cards instead of over them.
- It keeps what was added since: Steam invites, connection errors shown on screen, room search by host name, deleting recordings, HUD motion, reconnecting status, Escape closing one step at a time, and keyboard or controller selection that scrolls the list.

### Performance

- **Rooms:** a room that is loaded only because a teammate is inside it is no longer drawn for you, and rooms nobody needs are unloaded again. In 8-1 the large inside and outside areas used to stay on for the whole level. Option: `Performance / HideRoomsLoadedForTeammates`.
- **Two windows on one PC:** the window in the background is limited to 60 FPS, so the one you are playing in gets the graphics card. Option: `Performance / BackgroundFrameLimit`, 0 turns it off.
- The host samples enemies a few per frame instead of all at once. Guests refresh enemy replicas, room lookups and level objects in smaller steps.
- **A player joining mid-level** no longer makes the host freeze for a moment: the level is sent over several frames.
- Enemy swings and doors held open by a teammate skip far players before the expensive collision tests, and repeated sounds are dropped sooner.
- Starting a replay recording no longer reads the whole level twice, and portals are drawn once per frame in replays instead of twice.
- Steam packets, voice and the interface write less memory and redraw less.
- **A struggling host no longer collapses to a few frames per second:** expensive physics steps used to make the next frame owe even more of them. In a session a frame now owes at most 0.04 s, so below 25 FPS the game runs a little slower instead of freezing.
- **Things that fell out of the level** (enemies, bodies, loose furniture in 8-1) are ended instead of falling and being simulated until the level closes. An enemy lost that way counts as killed, so its wave can finish.
- While you watch as a spectator, your own body no longer writes a physics warning to the log 125 times a second.
- The check for players locked out of an arena runs four times a second instead of planning a route on every frame.
- The performance lines in the log now also show the game's own physics and engine time, split into scripts, simulation and navigation, and what the level had to carry: enemies, bodies, portals.

### Replays

- **The recorder's hands:** the weapon, arms, whiplash and carried item move exactly as they did, part by part.
- **The weapon's look:** the railcannon's charge, hot nailgun barrels, shotgun heat, the revolver's screen, the jackhammer's meter, the spinning chainsaw and your own weapon colours.
- **The recorder's screen:** crosshair, boss bars, messages, subtitles, parry flash, damage and underwater colours, power-up meter, final rank and Cyber Grind wave counter.
- The whiplash rope is drawn through portals, enemies that change their body when they die (Power, Minotaur) do so, and flames of flying projectiles move smoothly.
- A teammate's health bar shows healing during playback, and moving platforms no longer play their stop sound twice.
- Teammates' point of view now shows their arm, punch charge, style feed and weapon freshness.
- Cyber Grind and Sandbox sessions are recorded, and so are the results at the end of a level.
- Sky, fog, moving platforms, sanded enemies, blessing, radiance and electricity effects, fading beams and objects with more than one looping sound are played back.
- The health bar trail and stamina flash are animated like in the game.
- Recordings take 30 to 45 percent less memory while they are watched, and long ones no longer stop with the 512 MB error: the limit now follows the PC's memory. The file is opened in the background.
- Sounds of the recorder's screen stay out of the teammates' and the free camera's sound.
- The chosen player and camera stay the same in the next level of a session.

### Fixes

- **Leaving a level with two or more players:** the second half of the exit pit never turned on, so the party fell through an empty map and the results screen did not continue. It is now on for everybody from the moment the exit is entered, no room is unloaded meanwhile, and the host moves the party on by itself if nobody gets there in 5 seconds, also when the host is dead.
- **Checkpoints that start switched off** (the end of 4-4, and 0-E, 2-2, 5-2, 7-1, 7-2, 7-4 and 7-S) now also run on guests. A guest used to stay in an older copy of the room, without its enemies and without the exit the host was using.
- A guest finds the exit by its place when the room has another name on their machine.
- A guest is no longer hurt twice by an enemy explosion that both sides saw.
- Loose objects come to rest in the same place for everybody, even when the last packet is lost.
- A guest who joins late no longer gets an object switched off that the level has already switched on again.
- **Arena teleports (8-1 and others):** nobody is pulled out of the middle of a fight to the same spot any more. Only a player who never got inside the locked arena is brought in, at most twice, judged by the floor they stand on and no longer by a straight line to the arena's centre.
- **4-4:** the exit building rises after the last Malicious Face dies. The mod blocked that death's level event, in solo play too.
- **Malicious Face:** each one killed by damage counts as a kill again and gives its style and terminal entry.
- **Rooms that stayed locked after everything was dead,** in solo play too: a wave with a Malicious Face did not finish when the face was shot down, because the mod dropped that kill. This closed the way in 1-3 (both arenas before the exit), the sewers of 2-3, 0-1, 0-4, 1-2 and many later levels.
- Without a session the mod no longer steps into any enemy death.
- **Providence:** the lines on its flying shots reach as far for a guest as for the host, turn with the shot and hurt.
- **Muzzle flashes:** a teammate's shot no longer leaves a flat star floating in the air. The flash fades like in the game and is hidden by walls.
- Glow cards of enemy shots and explosions face the viewer and fade on a guest's screen.
- **V2, Malicious Face and Minotaur** aim at a teammate again. They failed with an error on every frame, which also cost FPS.
- Several smaller fixes to vitals, minigames, splashes, world mechanisms and voice.

### Compatibility

All players need **0.156.0 (network protocol 106)**. Replays from 0.154.0 and 0.155.0 still open. Offline test suites only; in-game validation is pending.

## 0.155.0

### Connection

- **Automatic reconnect:** a guest whose line drops goes back to the same room and seat by itself for up to 40 seconds. Health and weapons are kept.
- Each player has their own send queue, so a slow connection no longer delays the others.
- Clear reasons when a room closes, when a player is removed and when a password is wrong.
- Smaller, steadier traffic: positions are capped at 60 per second, parked trams and silent microphones send almost nothing.

### Combat

- **Player projectiles:** coins, rockets, cannonballs, nails, saws, magnets and drills are driven by the player who fired them, so every other player sees the real shot and its real path.
- **Remote weapons** use the game's own weapon variations, beams, muzzle flashes and sounds.
- **Gasoline and fire** are shared: stains, ignition and burning enemies.
- **V2:** nails and shotgun grenades now appear for guests and hurt them. Before, only the host was in danger.
- Health, hard damage, invulnerability and parries follow the game's rules for each player. A hit is no longer applied twice or lost.
- Guests see enemy enrage, blessing, sand and radiance looks, Gabriel's wings, the Cerberus orb, the shots of Minos' parasites and more attack effects. Moving sounds follow their source.

### Levels

- Scripted scene changes, pistons, level tools, minigames, splashes and the 2D platformer sections are synchronised.
- A guest's local copy of an encounter, door or checkpoint can no longer remove the host's.
- A guest's difficulty and preferences are restored after leaving a session.

### Replays

- Sounds, shots and animations are played from one ordered timeline: nothing is skipped at high speed or on a slow PC.
- Blood that was already on the walls, gasoline, fire and stains on moving surfaces are recorded.
- Portals are drawn, first-person weapons play their own animations, and dashes and teleports no longer smear.
- The recorder reuses its memory, which removes most of the garbage it created during fights.

### Interface

- New **BLOODLINK** menu, replay library, overlays and dialogs built from ULTRAKILL's own font, buttons, panels and sounds.
- English and Portuguese texts reviewed.

### Performance

- Doors, arenas, enemies, pickups and props are found through a live index of the level instead of full scene searches.
- Enemy updates, network packets and voice reuse their buffers.

### Compatibility

All players need **0.155.0 (network protocol 105)**. Replays from 0.154.0 still open. Offline test suites only; in-game validation is pending.

## 0.154.0

### Fixes

- **Providence Pincer:** guests now run the game's own beam from the host's origin and aim, so the rings, impact and flash play natively instead of appearing as four flat bands.
- **8-1 TV:** the TV stays on while any player is near it. The room or exit surface behind it is only turned off once nobody needs the passage.
- **Restored rooms:** arenas, waves, mechanisms, secrets and bonuses inside rooms cloned by a checkpoint can be addressed again. This includes the 4-4 wall and 8-1 arenas.
- **Respawn:** a guest whose rooms were restored receives the host's state for those rooms. Events that ran elsewhere no longer run twice.
- **Arenas:** an arena with no enemies of its own is no longer removed on guests before it starts.
- **Late join:** room states that arrive before their checkpoint rooms exist are kept and applied afterwards.
- **Gabriel:** hand weapons are replicated. **Parries** are checked against the projectile's travelled path. Frozen coins and slow nails are accepted.

### Replays (format 12)

- Blood stains on walls and floors are recorded and played back, including checkpoint saves and respawns.
- Colour and material changes on recorded objects are kept.
- Interface in English and Portuguese, with red death markers on the timeline.
- Less memory churn during playback, and more preparation done on the loading screen.

### Interface

- New player names above teammates, with a readable size at any distance.
- Missing Portuguese texts and broken characters fixed.

### Performance

- Scene lookups share one index, asset lookups are cached and heavy periodic work is spread across frames.

### Compatibility

All players need **0.154.0 (network protocol 104)**. Offline test suites only; in-game validation is pending.

## 0.153.34

### Fixes

- **8-1 TV:** arming the hallway portal's camera-visibility trigger is per player; a player still in the TV room no longer loses the TV when the camera moves.
- **Diagnostics:** Fraud portal deactivations and the first client states of each Providence Pincer are logged.

### Performance

- Periodic native scene scans are gated to one per frame (about a dozen systems' timers were aligned at level load); new `SceneScan` stage and `deferredScans` count in the perf line.
- Allocation-free stable identity hashing, cached negative wave lookups, reused lists, fewer HUD asset scans and audio-name reads.

### Replays (format 12)

- Every recorded object gets a unique path (shots, projectiles and gibs no longer merge into one jumping proxy).
- Reparented limbs, gibs and debris follow their new parent.
- Sprites (muzzle flashes, projectile cores) and trails (nails, coins, projectiles) are recorded.
- Glass shattering, breakables, gibs and limbs are hooked; corpses keep their pose; enemy attack effects are recorded in every mode.
- Runtime "(Instance)" materials resolve to their source asset on playback.

### Compatibility

All players need **0.153.34 (network protocol 103)**. Offline test suites only; in-game validation is pending.

## 0.153.33

### Fixes

- **8-1 TV:** the hotel-hallway portal trick (PortalMover enabling the moving platform that carries the TV's destination portal) now runs per player. Before, the first player entering the hallway moved that portal for everyone, so the TV of a player still in the TV room went black on the next camera/body movement and the passage closed. The host accepts traversals through these per-player portals.

### Compatibility

All players need **0.153.33 (network protocol 103)**. Offline test suites only; in-game validation is pending.

## 0.153.32

### Fixes (protocol 103)

- **4-4 V2 escape wall:** the host never registered the V2 exit trigger as a shared mechanism (playtest log: "no addressable identity" / "not eligible"), so the client's wall never broke. A dedicated relay sends the exit by position; clients resolve their own exit trigger, break the wall and reach the next checkpoint. Resyncs and late joins receive it too.
- **Providence Pincer on the client:** beams are drawn by the prefab's own LineRenderer instead of a rebuilt one, which showed a wide band with a stretched ring texture.
- **8-1 lobby doors:** door route zones (CopyPositionAndRotation.set_target only) run per player, so each player's door leads where it should; the host accepts traversals through those routed portals.
- **Arenas:** an arena whose path cannot be replicated no longer aborts native activation (the encounter stayed dead on that side).
- **Enemy AI:** destroyed remote-player targets no longer throw inside native enemy vision.
- **Coins, cannonballs, napalm, cores and gravity nails:** were rejected by a gravity limit of 20 (ULTRAKILL's gravity is 40), so other players never saw them. Capture no longer throws inside native Start.
- **Enemy snapshots:** one enemy's broken visual binding no longer aborts the broadcast of every enemy; replica Gutterman death no longer throws.

### Compatibility

All players need **0.153.32 (network protocol 103)**. Offline test suites only; in-game validation is pending.

## 0.153.31

### Enemies (protocol 102)

- **Explosions:** identified by their prefab root instead of the inner sphere name, sent once per explosion and rebuilt whole on the client; native damage rules for remote players; local duplicate explosions on the client are suppressed (fewer lights).
- **Providence Pincer:** sent in the owner's local space while attached, so the beam stays on the Providence during dodges and recoil.
- **Dying drones/virtues:** follow the host's crash trajectory and explode at the host's last pose instead of hovering for up to 5 s.
- **Enemy projectiles:** stop at remote players like native projectiles; retirements are sent with the snapshot so client visuals/lights disappear at once.

### Performance

- Scene queries use Unity's object index instead of recursive hierarchy walks (doors every 0.5 s, arenas, pickups, FinalRank HUD spikes).
- Mechanism rediscovery is one budgeted incremental walk (was seven full walks, 15-28 ms spikes).
- Replica ownership resolved once per second instead of per component per frame.

### Fixes

- Rooms no longer stream out under airborne players (rocket jumps, whiplash).
- New `World` stage in the performance report.

### Compatibility

All players need **0.153.31 (network protocol 102)**. Offline test suites only; in-game validation is pending.

## 0.153.30

### Fixes

- **Client FPS collapse (3-4 FPS in 8-1, also in 0-1):** the client retried every deferred scene-object state every 0.2 s, each failed lookup walking the hierarchy; with ~190 waiting states that cost ~260 ms per frame. Retries are now time-budgeted (1 ms/frame) with per-state back-off.
- **Host stutter:** client world resyncs are sent one section per frame instead of serializing the whole world in one frame (150-280 ms spikes); the post-checkpoint resync is requested only after the client's own respawn, once.
- **Remote nails (nailgun):** copies face along their flight like native nails instead of flying sideways as flat cards.
- **Remote explosions:** lifetime capped at 6 s (4 s on unusual data, was 30 s), lights fade out, and at most 4 remote explosions keep a light at once.
- **Replay recording:** smaller start-of-level budgets to avoid frame drops while the baseline is captured.
- **Diagnostics:** the mod's own warnings and exceptions now reach LogOutput.log (BepInEx drops Unity log output by default); the 4-4 V2 exit logs host publish and client receive/apply.

### Compatibility

All players need **0.153.30 (network protocol 101)**. Offline test suites only; in-game validation is pending.

## 0.153.29

### Fixes

- **Client shots invisible to the host:** a client that joined from the menu reported an empty weapon inventory, and the host kept that as its authoritative loadout for the whole session, dropping every client shot and showing the client unarmed. The host now adopts the first non-empty loadout and re-baselines it every level.
- **4-4 after the V2 escape:** after a client respawn restores checkpoint rooms, the client requests the host's full world state, so the broken wall and other scripted changes come back.
- **Weapon shots:** cosmetic projectiles keep the prefab's authored renderers and animations instead of showing placeholder sprites as flat cards.

### Fraud (protocol 101)

- Host-only native callbacks are relayed to clients: moving-wall arrivals in 8-1's Stretch Room (doors, screen shake), the Guttertank mirror break in 8-2, the False Starts room roll in 8-3, Geryon's phase change in 8-4 and hook point events.
- Cached mechanism ownership removes a per-frame client cost on Fraud's 90-280 activators per level.

### Replays (format 11)

- Native HUD emulation: railcannon, stamina colours, style meter/feed/freshness, arm icon, speedometer and HUD type follow the game's own rules; no duplicated friend cards, no one-frame lag.
- Blood, muzzle flashes, smoke and sparks: particle proxies now render.
- Saw chain and remote projectiles move at 60 Hz.
- New ULTRAKILL-style UI: loading screen with real progress %, timeline scrubber, speed, POV and free-camera controls.

### Compatibility

All players need **0.153.29 (network protocol 101)**. Offline test suites only; in-game validation is pending.

## 0.153.28

### Weapons (protocol 100)

- Other players' shots are drawn with the game's own prefabs for every weapon and mode: revolver beams with ricochets and coin chains resolved by the shooter, shotgun pellets per pump charge with impact effects, hammer impacts, cores, nailgun magnets/zappers, railcannon (electric, screwdriver, malicious), rockets, cannonballs, napalm and knuckleblaster waves. Weapon explosions are shown to everyone, harmless on the viewer's machine.
- Fixed remote weapon sounds being re-broadcast as the viewer's own audio, cosmetic projectiles passing through walls, and cosmetic copies running native Awake logic.

### Replays (format 10)

- Fixed-rate capture (20 Hz by default, `Replay/CaptureRate`), incremental recorder and budgeted discovery: no per-sample full-scene work, no GPU stall for the cover image, mesh copies only for runtime meshes.
- New binary format 10 with smaller keyframes built on the background writer; formats 2-9 still open.
- Smooth playback: per-sample transitions, Catmull-Rom/Hermite interpolation, interpolated remote camera.
- Records blood, explosions and projectile trails in BASIC mode, spawned lights, beams, harpoons, landmines, shockwaves, insignias, lightning, and the other players' HUD cards.

### Fixes

- Host logs dropped client hits per reason in the sync diagnostics.
- Missing audio clips/projectile prefabs no longer trigger asset scans every second.
- Long traversals over voids are no longer pulled back on the first frame.

### Compatibility

All players need **0.153.28 (network protocol 100)**. Offline test suites only; in-game validation is pending.

## 0.153.27

### Fixes

- **4-4 wall after the V2 escape:** the client now breaks the wall (and gets the checkpoint behind it) from any state that says the V2 exit fired, including resyncs and late joins, not only from the live event.
- **Providence beam (client):** a host frame hitch no longer deletes and rebuilds the live Pincer beam mid-attack.
- **Remote shots:** other players' revolver and railcannon shots use the game's own beam in its native visual-only mode, with the native impact effect. Shotgun blasts show the real pellets.
- **Host stutter:** damage reports from clients share hazard scans for 0.1 s instead of running up to 18 full-scene searches each.

### Compatibility

All players need **0.153.27 (network protocol 99)**. Offline test suites only; two-player in-game validation is pending.

## 0.153.26

### Fixes

- **4-4 (V2 chase):** triggers that only the boss enters are now owned by the host and replicated to clients. Doors and geometry the boss opens no longer depend on the client's replica reaching the trigger.
- **8-1 start TV:** the channel pair is recognized even when the two screens' entry points differ, so one player's channel change no longer removes the passage for the other. Unprotected Fraud TV deactivations are now logged once per object.
- **Stutter:** the global `SetActive` guard resolves its scene/session state once per frame and caches component lookups. The mechanism fallback rescan runs every 8 s instead of 2 s (checkpoints still trigger an immediate rescan).
- **Enemy explosions (client):** unknown explosion names no longer trigger a full asset scan every second. A missing prefab is skipped for 30 s.
- **Replay capture:** a full mesh queue no longer copies mesh data only to discard it, and the warning is logged at most every 30 s.
- **V1 preview in options:** weapons spawned after the preview opens are visible, the model no longer shimmers, and loading no longer rescans all assets every second.

### Compatibility

All players need **0.153.26 (network protocol 99)**. These fixes were checked with the offline test suites only; two-player in-game validation of 4-4, 8-1 and the Fraud levels is pending.

## 0.153.25

### New destinations

- **Sandbox** is now selectable in the host menu. Steam parties can enter the stock `uk_construct` scene for shared combat, with the host in control of native enemy spawning.
- **Cyber Grind** is now selectable in the host menu. The host owns wave generation and shares the built-in arena pattern, wave number and enemies remaining with clients. Joining players receive the current arena state.
- Cooperative Cyber Grind uses BLOODLINK's party death flow and leaves solo leaderboard records alone.

### Release changes

- Removed the temporary Local Host and Local Client controls and their transport from the public build. Public sessions use Steam.
- Kept the lobby startup guard, campaign switch and gate synchronization, and individual collection of V2 arm drops from the preceding builds.
- Rebuilt the package documentation with setup, game modes, bindings, chat commands, the gameplay trailer and credits.

### Compatibility

All players need **0.153.25 (network protocol 99)**. Replay format remains **9**. The new destinations cover the built-in map and arena layouts. Full Sandbox prop editing, custom Sandbox saves and custom Cyber Grind patterns are outside this release's support. Release checks were run with ULTRAKILL closed. Two-player in-game validation of the new destinations is pending.

## 0.153.24

- Fix early startup when BepInEx initializes Bloodlink before Unity loads its first scene.
- Add Local Host and Local Client under Options → Local Test. Two instances on one PC use the same gameplay protocol and lobby flow as Steam sessions.
- Keep protocol 98 and replay format 9.

## 0.153.23

- Synchronize native Limbo, Greed and shotgun switch interactions. Each participant keeps native save progress for switches the game marks as persistent.
- Replicate the host's campaign gate locks, including the alternate weapon altar in 1-4 and the Prime doors. Preserve the game's requirements and each player's rank data.
- Replicate when and where authored weapon rewards appear, including the arms dropped by V2. Each player can collect their own copy even after the host has collected it.
- Synchronize the authored world activation linked to weapon pickup for client-first collection.
- Update everyone to protocol 98. Replay format remains 9.

## 0.153.22

- Keep enemy targets available after the host dies, even if the remote V1 model is still loading. Sisyphus Prime reads his teammate target's slide and velocity.
- Replicate the native V2 chase wall swap in 4-4 and retire recovery points from the previous arena when the passage opens.
- Synchronize native boss bar visibility and keep the world simulation running while a teammate uses the pause menu.
- Route authored world buttons through the host, including the mixed elevator and secret keypad actions in 8-2. Late joiners receive the keypad completion state.
- Reduce repeated portal target checks, room door scans and effect updates after interpolation has settled. Damage checks and effect lifetimes stay active.
- Update everyone to protocol 97. In-game progression and FPS measurements are pending.

## 0.153.21

- Expand native enemy effect replication across Ferryman lightning, Mindflayer beams, Swordsmachine blades, Guttertank rockets and mines, Power effects, black holes, Leviathan beams and Idol.
- Resolve remote-player contact for selected enemy attacks on the host. Keep existing projectile, explosion and shockwave replication to avoid duplicate hits.
- Replicate procedural poses for several enemies, including Leviathan's head and tail and the aiming bones of Turret, Gutterman and Guttertank.
- Suppress independent client AI on Wicked, Mandalore, Idol and Leviathan's head and tail. Keep detached effects tracking when their original enemy is removed.
- Update every participant to protocol 96. Replay format remains 9. Offline checks passed. In-game combat, effect fidelity and performance validation are pending.

## 0.153.20

- Fix the replay clock applying recorded slow motion twice and potentially remaining stuck on a hitstop sample. Saved timestamps already use unscaled time.
- Split replay scene discovery across frames, reuse unchanged poses and interpolation buffers, and store particles contiguously. Remove the opening full-scene serializer roundtrip from the Unity thread.
- Serialize and save readable replay meshes on the disk worker with a bounded queue; publish completion only after pending assets finish.
- Fix remote projectile resource lookup using native loaded weapons instead of removed controllers on third-person meshes. Add native-material revolver traces and capture remote cosmetic projectiles for replays.
- Track sawblade and chainsaw poses with reliable creation/removal, ordered movement updates, late-join snapshots and world reset cleanup.
- Consume host animation layers for scripted boss/chest death sequences while leaving ordinary ragdoll physics native. Preserve the last replicated animator-enabled state at death.
- Scope mechanism/arena discovery to the active scene and cache next-destination rank bindings. Existing 0.153.18 logs showed periodic HUD/mechanism CPU spikes; no in-game before/after FPS measurement was performed for this build.
- Add live RGB customization with apply/cancel, keep the V1 preview active while editing, and add level chapter navigation to replay controls.
- Protocol 95; update every participant together. Replay format remains 9. Offline checks passed; co-op rendering, complete effect coverage and performance still require in-game validation.

## 0.153.19

- Removed the temporary LOCAL HOST and LOCAL JOIN buttons from the main panel.
- Added the trailer link and special thanks to JONES BRAVO in the credits.
- Includes the isolated synchronization review: Prime effects, warning columns, V2 hitbox state and deferred shockwaves.
- Reduced repeated Steam ping queries and allocations in prediction and mechanism polling.
- Protocol 94. Static/isolated regression checks passed; full co-op visual and performance validation remains pending.

## 0.153.12 - Fraud TV passages and rail carts

- Keep the original Fraud TV entrance available to each participant until that player actually traverses it. Apply the requested alternative channel after traversal returns, with mutually exclusive portal surfaces; a leader no longer consumes the follower's entrance.
- Prevent native retirement of structurally verified Fraud view surfaces before OnDisable runs. Keep single-route TV portals available during the session, and register live checkpoint-room copies without a periodic full-scene scan. Offline behavior and checkpoint templates remain native.
- Fix cart playback freezing when a track endpoint is temporarily unresolved: use the authoritative recorded pose and retry track binding. Extrapolate native rail motion using scaled time, respecting pause and slow motion.
- Exclude carts from legacy generic rigidbody pose discovery, requests and application so it does not compete with TramSync. Cart activation and other world progression still use their existing paths.
- Add typed, bounded cart commands for speed-up, speed-down and electrical boost. Client actions are checked by the host for readiness, fresh living-player state, range, rate and sequence before native execution.
- Refresh the README with the project trailer, controls, actual slash-command aliases and permissions. Text files use UTF-8 without BOM.
- Protocol 88 requires all participants to update together. Replay format remains 9. Build and deterministic coordinator/codec regressions run with the game closed; actual portal rendering and riding physics still require co-op validation in Unity.

## 0.153.11 - Fraud effects, explosion cleanup and frame work budgets

- Prewarm Providence assets from inactive authored enemies as well as active waves. Back off failed Addressables requests and recover invalid cached handles instead of retrying them every frame.
- Stop local Animators from overwriting host-captured transforms in fully mirrored cosmetic attack copies. Replicate supported material color/tint fades, light intensity and native portal layers. Enemy mesh/effect layers also follow authoritative mirror-phase changes.
- Add typed Mirror Reaper GroundWave and teleport presentation. Its authored wave has 71 transforms; the bounded attack hierarchy limit is now 128. Remote wave parries send a typed request; the host validates a fresh living-player snapshot, reach, aim cone, sequence and rate before invoking the native parry.
- Track the additional material clone retained by native Explosion.Start. Enable native root explosion growth/fade on the remote copy and clean up orphaned explosion/Prime cosmetics with a bounded lifetime, respecting actual pause menus and positive slow motion.
- Cache next-exit component queries, skip rediscovery of completed arenas with open doors, and budget mechanism discovery and remote explosion creation across frames. Damage authority is unchanged. Cosmetic explosion queues remain bounded and may omit stale/overflowed visuals under overload; atomic Unity calls can still exceed a frame budget.
- Stop client damage/heal source searches once the existing maximum already authorizes the requested amount. Query enemies for water damage only after a live water overlap is found. Source eligibility and final authorized amounts are unchanged; no cache delay is introduced for fresh attacks.
- Add a compiled review index and individual review files for all 43 installed EnemyType values, plus a serialized enemy inventory for 8-1 through 8-4. These identify routes and remaining work; they do not certify every attack, secret, material or callback.
- Protocol 87 requires every participant to update. Replay format remains 9; absent legacy layer fields preserve authored layers. Release and isolated codec/IL/policy tests pass with the game closed. Actual co-op appearance and FPS have not been measured on this build.

## 0.153.10 - Malicious Face presentation and campaign inventory

- Add the native Malicious Face head transform to procedural pose replication. Its aiming code runs outside the Animator and remains disabled as AI on clients.
- Add typed presentation for Malicious Face beam, charge, spark and enrage prefabs. The remote beam does not execute native raycasts, damage, AI or progression events; existing projectile/explosion authority remains in charge.
- Send first effect states reliably. A short cosmetic Malicious Face beam received and removed in the same pump gets a bounded 50 ms presentation window when no visual was created yet.
- Replicate native effect light intensity alongside activation and pose. Protocol 86 requires every participant to update. Replay format remains 9.
- Generate an authored-record inventory for all 54 scenes listed in the local atlas, with enemy controller candidates, world interaction candidates and callback identities. This inventory identifies review work; it is not a claim that every mechanism/attack has runtime validation.
- Build and production codec/IL/policy checks run with the game closed. Complete co-op gameplay, every secret, every enemy effect and actual FPS remain pending runtime validation.

## 0.153.9 - baseline recovery, beams and return passages

- Fix activation baselines missing a nonzero sequence. The installed log showed repeated scene-baseline encoding failures that interrupted late-join/resync delivery. A malformed entry now leaves other valid entries deliverable and logs a bounded warning.
- Normalize beam interpolation rotations and choose the matching quaternion hemisphere. Avoid a deep snapshot copy when the displayed effect has already reached its target.
- Preserve structurally verified self-retiring TV surfaces during co-op, allowing native audio retirement while keeping a return passage available. Mixed progression event graphs remain excluded.
- Accept the native 4-4 outro teleport through its host-authorized scripted fade permission, rather than requiring a nonexistent trigger collider.
- Recognize camera-dependent PortalFlipper orientations during authored doorway geometry validation without relaxing aperture or movement limits.
- Preserve existing multiple-rig boss animation, transition and effect adapters. No universal per-level/boss runtime validation is claimed. Protocol 85; replay format 9. Game not launched or installed during this review.

## 0.153.8 - TV/passage protection and Providence presentation

- Add a scoped remote-deactivation guard for objects carrying `Portal`, `OnCameraVisible` or their children. Host camera retirement, `ChannelChanger`, room streaming and remote UnityEvents can no longer switch off a TV/passage quad on the peer that did not trigger it. Local native visibility and portal rendering continue to own that state.
- Exclude portal quads from generic scene-state tracking and apply the local-presentation guard to delayed/base-line scene states as well.
- Prewarm Providence primary and Pincer Addressables assets on clients, and register any newly created Pincer in `Drone.ShootSecondary` even if the IL transpiler did not mark it. This closes the missing-attack path where the client had no loaded Pincer prefab or no host capture marker.
- Budget native mechanism discovery across frames instead of scanning every activated `ObjectActivator` in a single frame. Skip item replication on a host with no clients, and keep the host-alone native path for doors, rooms and activators.
- Protocol remains 85; replay format remains 9. The game was kept closed; visual co-op and runtime frame-time validation remain pending.

## 0.153.7 - Fraud traversal, TV residency and Pincer presentation

- Add a typed traversal claim (protocol 85) for authored portals and `TeleportPlayer`. The client reports its stable source component, exact pre/post root and camera positions, velocity and every portal link in the native chain; the host validates the claim against its own scene and accepts the native result instead of clamping it to a guessed straight-line displacement. Stale pre-warp position corrections are ignored while the traversal grace is active.
- Keep portal endpoint rooms resident while either side of a Fraud passage can be viewed or traversed. Room streaming still unloads unrelated empty rooms. The TV/audio classifier now accepts cosmetic `FadeOut` branches and excludes their targets from generic scene-state replication, so one player's camera retirement no longer turns off a TV needed by the other player.
- Defer automatic door close on the host while a living teammate remains inside the `DoorController` zone, and defer replicated close snapshots on the same condition. Doors still lock/open through the existing authoritative state path.
- Hosting alone keeps native single-player `ObjectActivator` authority; shared activators switch to party-driven control only when a client is present.
- Rename Providence Pincer interpolation to start from the pose actually on screen, eliminating the one-packet backward snap that produced frozen or misaligned segments. Pincer visuals have a bounded 0.75 s loss timeout; generic effects retain 1.5 s.
- Add a bounded BURR adapter registry to diagnostics and a technical report with static evidence and runtime limitations. Protocol 85 requires all participants to update; replay format remains 9. The game was kept closed, so visual/runtime co-op validation remains pending.

## 0.153.6 - enemy animation, Providence and Fraud portals

- Address enemy Animator components by stable relative identities instead of sending one primary rig. Include each rig's parameters, layers and transition blend. Restore native death playback speed when the last live state was paused by hitstop. Track limits are bounded and reported when exceeded.
- Carry explicit hierarchy activation for enemy effects, and apply particle Play/Stop changes without recursively restarting independent child effects.
- Map Providence/Pincer and Geryon effects against their authored prefab hierarchy. Runtime portal segment children no longer change node identity or prevent updates. Interpolate matching beam segments between snapshots; topology changes snap to the new authoritative geometry. Remove effects without reading already-destroyed child transforms.
- Load Pincer prefabs once per Addressables key instead of once per enemy ID, with asynchronous retry after failure. Preserve actual world scale when effects change parent.
- Recognize native, authored portal crossings in movement validation using the current movement budget and entrance/exit geometry. Keep visual TV culling local to each participant while preserving shared progression and route controls.
- Remove per-fragment LINQ closures, temporary broadcast arrays, redundant received-envelope copies and temporary fragment-header arrays. Reuse replay world-path scratch collections without sharing mutable snapshots with the writer thread.
- Protocol 84 requires matching versions for all participants. Replay format remains 9. The game was kept closed; actual FPS, complete level traversal and visual co-op behavior still require runtime validation.

## 0.153.5 - attack presentation and host overhead

- Add explicit host-state presentation for Geryon's bow beams, clap and launch effects, Deathcatcher's opening/charge effects, and Providence's Pincer beams. These native attacks do not all use the generic Projectile component. Match the host's beam geometry, portal segments, activation and damage state instead of running independent client attack selection.
- Include Providence's procedural wing rotations in the enemy pose stream. Protocol 83 requires everyone to update together; replay format remains 9.
- Retain native portal-aware projectile presentation, cache resource lookups and spread new remote projectile creation across frames rather than materializing an entire burst in one receive callback. Include the native hook and world-mechanism synchronization adapters from the development builds.
- Correct remote explosion expansion when the native global size multiplier is active. Bound cosmetic lifetimes, release instance-owned materials and remove remote effects on reset. Native host attacks remain authoritative.
- Release instance materials created by native shockwave fades and remove remote shockwaves on session reset without changing their normal growth, collision or damage rules.
- Reduce host-only overhead when no client is connected: skip unused network captures and voice capture, avoid repeated microphone device enumeration, separate traversal scans, cache door lookups and move replay metadata serialization/writes to the disk worker.
- Preserve current activation differences for late joiners, alongside the existing door, item and mechanism baselines. Retry remote player template discovery after the cooldown rather than indefinitely postponing it.
- Add optional stage timing diagnostics (`Diagnostics.PerformanceTracing`) with bounded storage and a five-second summary in the BepInEx log. These are CPU scope timings, not GPU measurements.
- Release and offline regression checks were run with the game closed. Every boss, every effect, actual frametimes and complete co-op sessions have not been validated in-game; this release does not claim universally perfect synchronization or zero stutter.

## 0.153.1 - lobby, world synchronization and frame pacing

- Avoid preparing or reloading the main-menu scene when joining a lobby. Publish players after a validated handshake and show connection failures in the room browser.
- Clear stale enemy identities and state revisions on disconnect/reconnect. Give native checkpoint room clones stable identities distinct from inactive backup rooms; refresh discovery after reconstruction.
- Preserve authoritative enemy IDs through boss teleports and distinguish prefab archetypes sharing the same EnemyType, including Flesh Prison eye variants. Keep client damage independent of whether the host is alive.
- Prepare native Prime/legacy-controller references without starting client AI. Synchronize animator playback with host hitstop/slow motion, enrage effects and native death presentation. Add Sisyphus attack telegraphs/trails and native physical shockwaves with authoritative damage validation.
- Synchronize native trams, connected wagons and speed controls. Controls account for living remote riders when the host is far away. Add explicit panel-puzzle, BloodFiller and CoinActivated state/interaction adapters used by Violence and Fraud.
- Complete validated level exits through native results when trigger initialization or spectating would leave a peer without results. Restore menu checkpoint/mission restart as a coordinated party reset; Normal mode still blocks personal R respawning.
- Reduce repeated sorted scene/resource scans and hierarchy work, cache loaded audio/prefabs, spread component discovery, bound callback batches and remove obsolete checkpoint identity entries.
- Release compiles with no errors or warnings. Offline checks: 4,933 protocol, 11 animation and 1,084 synchronization regressions. Static inventory reviewed against installed game files. Protocol 81 requires matching versions on all participants; replay file format remains 9.
- The game was not launched during this review. Multi-client gameplay, every level mechanism, visual timing and actual FPS/frametime improvements remain pending runtime validation.

## 0.153.0 - Normal checkpoint rules and Chaos mode

- Normal mode immediately enters spectating and suppresses the native death/restart screen. R, checkpoint restart buttons and remote respawn requests cannot revive a fallen participant.
- A living teammate activating a fresh checkpoint revives the dead players. An all-dead party restarts through StatsManager.Restart and the native CheckPoint room reconstruction, including authored boss/room state and checkpoint map variables. Before the first checkpoint, the existing synchronized level reload is used.
- Add a coordinated prepare/ready/start barrier for checkpoint reconstruction. Each attempt receives a new world generation; stale enemy, door, item and player packets from the previous attempt are discarded. Disconnects are removed from the waiting roster and late joins wait until the reset completes.
- Add Chaos mode for unlimited manual R/button respawn or spectating, without restarting the encounter for the other players. Museum chess keeps mode ID 1; Chaos uses ID 2.
- Improve the spectator panel with native font, teammate name/health, previous/next controls, mode-specific instructions, immediate Normal spectating and camera/body restoration after revival.
- Fix active enemy animation controller selection across boss phase hierarchies and clamp nonlooping animation endpoints. Allow vetted animated geometry to become visible without enabling client AI, animation events or root motion. Remove factory-owned runtime replicas before checkpoint reconstruction.
- Protocol 80; replay format remains 9. Offline build, protocol and animation checks only: the game was not launched and multi-client runtime/visual validation remains pending.

## 0.152.19 - teammate HUD screen bounds

- Replace teammate anchor-only positioning with camera viewport/safe-area layout. At 1920x1080 each card uses a 340x88px region with an 18px margin; dimensions scale with the actual game viewport.
- Project every active cloned graphic's corners, uniformly shrink the card and correct its position to keep the native hierarchy inside its allotted screen region. Camera projection and parent inverse transforms replace assumptions about inherited HUD scale. Refit after camera/layout changes.
- Added screen-bound and non-overlap tests across six resolutions and rosters up to 16 participants. Actual Unity rendering remains unverified; the game was not launched.


## 0.152.18 - native teammate health HUD

- Replace generic teammate cards with copies of the stock StatsPanel/HealthBar hierarchy in the upper-left HUD, preserving native background, health geometry, font/material, perspective orientation and proportional scale. Show name and health without avatar or weapon rows; hide the old session strip in this area.
- Retain authored slider ranges, so normal health is not forced onto a 200-point full-scale bar. Bind each clone only to its player's snapshot with live HUD scripts disabled; remove unrelated stamina/rail widgets.
- Fit cards uniformly across aspect ratios, update movement outside the data refresh throttle, and clean up label references on roster changes. The next-map panel and prediction are preserved.
- Release build: zero warnings/errors. 4478 offline checks passed, including native panel fit/aspect/invalid-template tests. The game was not launched; actual appearance remains unverified.


## 0.152.17 - next-map prediction

- Resolve the next-map HUD during gameplay from scene-local FinalPit exits, including inactive objects, excluding fake ends. Prefer normal progression over secret/Prime entrances until the actual destination is selected. Keep host-provided destinations and explicit FinalRank targets ahead of predictions.
- Add a fallback route inventory extracted from 45 installed scene exports, covering secret returns, Encore, Prime, intermissions and Fraud. 8-4 predicts EarlyAccessEnd rather than an unavailable 9-1.
- Preserve destination status when an image is unavailable and reject cached host destinations associated with a previous local scene. Prediction is display-only and never triggers scene loading or changes puzzle logic.
- Added route selection regression tests; 4468 protocol checks passed. Build and offline checks only; the game was not launched.


## 0.152.16 - next map in the native weapon HUD

- The next-map card now lives inside the game's own GunCanvas as a real child of the native weapon HUD instead of the separate BLOODLINK canvas. It reuses the official HUD panel sprite, material and opacity, sits just above the speedometer strip (or above the weapon/health stack when those elements are hidden), and follows the stock HUD tilt, aspect compensation, camera shake and velocity sway automatically.
- The separate 3D canvas keeps the session status and teammate cards. Interface > HudMotion continues to control only those extra panels; the next-map card now uses the game's native HUD motion, including the stock reduce-HUD-motion preference.
- No protocol or replay format change (protocol 79, replay format 9). Release compilation passed; in-game rendering remains unverified.

## 0.152.15 - client scene changes, real hitstop and HUD review fixes

- Level changes authored in the world now work from any participant. AbruptLevelChanger (AbruptChangeLevel, NormalChangeLevel, PositionChangeLevel, GoToLevel, GoToSavedLevel) and OptionsManager.ChangeLevel/ChangeLevelWithPosition are patched: clients never load a scene locally - they request the host (new message 72, bounded UTF-8 codec), and the host validates the requester (fresh snapshot, alive, mechanism rights, near an authored trigger), resolves mission targets against its own catalog and confirms the scene actually exists in the installed game, then performs the load through SceneHelper.LoadSceneAsync so the existing multiplayer readiness flow moves everyone together. The host's direct SceneManager.LoadScene path (ChangeLevelWithPosition) is rerouted through the coordinator so it can no longer strand clients. Idempotent per player sequence; duplicates and out-of-transition requests are dropped.
- Replay now records the per-sample Time.timeScale (default 1, old files unaffected). Playback advances the clock with the recorded scale, so real hitstop and slow motion freeze/slow the replay exactly where they happened, distinct from the user's replaySpeed control. Fixed the expansion path in the compact replay buffer, which rebuilt frames without the new timescale field and would have silently dropped the track. The isolated memory checker now runs against the real current sources and verifies the timescale track end-to-end.
- 3D HUD review: the panel plane is additionally clamped inside the HUD camera's far clip plane, keeping the GunCanvas distance as the primary placement. The 0.152.14 voice gain curve, AGC/gate, Prime mission wire format and arena skull/puzzle rules are re-verified.
- Offline protocol checks (4,425 assertions) now include the scene-change wire contract (kinds, missions, truncation, control characters) and the replay clock scale math (hitstop, slow motion, clamping, fallback). Replay preparation on an existing 290-sample recording: 10.5 s, 63.6 MB retained, worst pair acquisition 4.79 ms. Protocol 79; replay format 9 (additive optional fields only). The game was not opened: in-match trigger flows, HUD rendering and audio quality still require in-game confirmation.

## 0.152.14 - live 3D HUD, voice repair and replay POV viewmodel

- The gameplay panels are now a real world-space Canvas parented to the game's own HUD camera ("HUD Camera" under the main camera), rendered by that camera at the GunCanvas distance and on a layer the HUD camera demonstrably draws. Panels inherit the native FOV, aspect compensation (hudCam.localScale.x), zoom, camera shake and post-processing instead of a flat ScreenSpaceOverlay. The player HUD keeps working untouched.
- New live panels: session status, a top-center next-map card (official LevelSelectPanel/SecretMissionPanel thumbnail, real mission number/name) and top-left teammate cards with Steam avatar, name, weapon and a clone of the official health bar showing real networked health. Updates mutate existing widgets; cards are rebuilt only when the roster changes. No crown, no clicks, no local health on teammate bars. Interface > HudMotion 0-1 controls the native-style walking sway.
- The next map is now host-authoritative (protocol 79): the host publishes its resolved destination (FinalRank target, secret exits, level defaults) and clients display that instead of their own divergent local FinalRank/StockMapInfo. Message type 71 NextDestination; host publishes on transition prepare and every 2 s while in-game.
- Voice: the codec now accepts the raw PCM16 flag (bit 2) that the Windows microphone always emits, so Windows capture no longer silently falls back to the Steam codec. Per-speaker gain is a capped 2.5x curve (max 6x) instead of up to 24x; the soft knee is wider and sits at 0.9. Capture adds slow-attack AGC (max ~3.5x) and a -48 dBFS silence gate. Playout priming dropped from 120 ms to 40 ms, initial queue delay from 60 ms to 30 ms, and a burst over the reorder window drops only the oldest frame instead of clearing the queue. Leaving a session restores the original Windows output endpoint.
- Secret mission locations carry mission numbers as ushort: Prime Sanctum pits (666-668) no longer truncate to 154 and get silently dropped by the host.
- The arena watchdog no longer treats "locked door in a room with enemies" as a combat encounter unless the door has an authored enemyIn controller, and the combat-end repair never unlocks or broadcasts skull/puzzle doors with pending locks. Both rules are pure, tested helpers.
- Replay: the POV viewmodel is enabled with the weapon posed exactly where the live first-person weapon sits relative to the player camera, keeps authored renderer layers, adds velocity-driven sway and preserves the existing recoil. Recorded POV views now carry each participant's real native HUD pose (GunCanvas relative to the HUD camera), so remote POVs use recorded data instead of the local rest pose. Old recordings without these tracks keep the previous fallback.
- Offline protocol checks (4,405 assertions) cover the real codecs: PCM voice round-trips, voice buffer gain/envelope bounds, Prime mission wire format, next-destination validation, arena gate policy and the HUD frustum math. Replay preparation checks still pass on an existing 290-sample recording (13.0 s prepare, 63.6 MB retained, worst pair acquisition 5.59 ms). Protocol 79; replay format 9. The game was not opened: native rendering, weapon framing and in-match behaviour still require in-game confirmation.

## 0.152.13 - replay cadence and native 3D HUD

- Bind recorded values to the level's actual native HUD widgets. Preserve original world/camera-space geometry, fonts, materials and layout, and render through a dedicated output camera copied from the game's HUD camera. No HUD cloning, pruning or conversion to a flat overlay. Restore native UI properties on exit.
- Replay avatar animation advances on the replay clock and bypasses the live remote-player LateUpdate. Interpolate snapshot velocity, capture current local rigidbody velocity, and reset speed to 1x when opening a recording.
- New recordings sample projectile transform motion, displayed player roots and the recorder's camera/HUD poses at up to 60 Hz, subject to frame rate and a bounded pending-sample budget. Old recordings retain their saved timing resolution. Remote POV data remains limited to the camera/HUD statistics actually received by the recorder; exact local HUD pose tracks are available for the recorder's POV.
- Avoid scanning static object bindings on every render update and fix the static-to-moving interpolation transition. Freeze the native scene optimizer during replay so recorded visibility remains authoritative.
- Release compilation and static metadata audit passed. Offline checks preserve old recording snapshots and new optional motion/HUD tracks through preparation. Native rendering and animation playback still require in-game confirmation.


## 0.152.12 - compact replay preparation

- Store decoded sparse deltas instead of a complete expanded world snapshot for every timestamp. Share identical track states and path strings; expand only a bounded four-snapshot playback cache. Playback seeks require no disk decompression.
- The memory budget now checks retained managed memory after collection before rejecting a recording; temporary decoding allocations no longer trigger the previous gen-0-only check.
- Offline tests with actual recordings: 424 samples prepared in 15.2 s / 78.8 MB retained; 966 samples in 18.4 s / 153.3 MB retained. Six seeks per recording matched independently reconstructed poses, object states and visual definitions. All 424 sequential pairs were available; worst pair acquisition 4.91 ms in this run.
- The game was not opened. These measurements cover data preparation and reconstruction, not scene rendering or HUD visuals.

## 0.152.11 - replay preparation cost and progress

- Reuse sequential delta dictionaries during full-segment decoding instead of rebuilding them from each preceding complete snapshot.
- Preparation now displays decoded sample count and percentage. Full-segment preparation still depends on recording size; in-game loading time was not measured.

## 0.152.10 - prepared replay playback

- Decode the complete segment before loading its scene. Playback and seeks use prepared samples without streaming or cache eviction. Preparation has a 512 MB managed-memory growth budget and a timeout with an explicit error.
- Native HUD lookup includes inactive scene widgets, restores layout ancestor visibility and canvas-group opacity, and resets overlay root rotation. Runtime appearance remains unverified.
- Release compilation passed. The game was not opened. This does not guarantee absence of rendering or garbage-collection stutters.

## 0.152.9 - replay buffering

- Playback now preloads up to 2 seconds of decoded replay frames and retains a bounded 24-frame rolling cache instead of only decoding three samples ahead. Scene loading warms the first eight samples before playback begins, reducing recurring `BUFFERING NEXT SAMPLE` pauses.
- A missing sample still holds the last complete image and pauses the replay clock, so playback resumes at the correct timestamp after decoding rather than skipping recorded actions.
- Release compilation and static audit passed. In-game performance was not measured.

## 0.152.8 - replay props, shots, and POV HUD

- Basic replay capture now tracks rendered props with rigidbodies/animators and player/enemy projectile components, with capture priority below enemies, doors, and breakables so scene debris and weapon objects are less likely to be dropped by the 1,500-renderer budget.
- Playback places muzzle flashes and tracer origins at the recorded avatar's weapon height instead of the view-camera position, while keeping the camera ray as the recorded aim endpoint.
- Added a replay POV identity/health card with the selected player's name, weapon, and health bar so health remains visible even if the native HUD clone cannot be built from the current scene.
- Release compilation and static audit passed. No game was opened; appearance, projectile presentation, and captured props require in-game confirmation. Previously saved files cannot gain objects or HUD samples they did not record.

## 0.152.7 - dedicated replay output camera

- The 0.152.6 runtime log showed the native `Main Camera` completed rendering callbacks and its color buffer existed, but the visible composite remained frozen. Playback now uses a dedicated camera copied from the level's native camera settings, rendered directly to the display above the game's MRT-composited cameras.
- Keeps the native camera enabled and synchronizes its pose/FOV with the replay camera so level portal and post-process services still receive the current replay view. The replay output camera clears and renders the scene independently; its camera pose is restored/destroyed cleanly when leaving or changing replay segments.
- POV controls explicitly state when the selected recording contains only one player. Existing legacy recordings still cannot recover world changes that were never saved; new complete playback requires format 9 recordings.
- Release compilation and static metadata audit passed. The game was not opened, so visual output and the interaction between the direct camera and ULTRAKILL portals remain unverified.

## 0.152.6 - refresh replay camera view matrix before rendering

- The 0.152.5 runtime log showed the main camera completed over a thousand pre-cull/post-render cycles with an active post-process color buffer, even while its position changed and the screen stayed still.
- Replay now resets the main camera's world-to-camera matrix in `Camera.onPreCull`, after movement and immediately before Unity culls/renders. This makes the view matrix derive from the replay-owned transform instead of any cached player-camera matrix.
- Keeps the HUD overlay pruning and render diagnostics from 0.152.5. Release compilation and static metadata audit passed. The game was not opened; this matrix-refresh correction still needs runtime confirmation.

## 0.152.5 - prevent replay HUD from obscuring the scene

- The 0.152.4 runtime log proved the moving camera was the exact same object used by ULTRAKILL's main render pipeline (`playerCameraMatch=True`); the camera-reference mismatch hypothesis was ruled out.
- Replay HUD cloning now strips `Graphic` components from layout ancestors and removes copied `RawImage` surfaces, while retaining the actual health, style, stamina and weapon widget subtree. This prevents a full-screen or stale camera/feed overlay in the source canvas from covering the moving world view.
- Added per-run camera pre-cull/post-render callback counts and render-pipeline health to free-camera diagnostics. This will distinguish a camera that Unity renders from a view obscured later in the pipeline.
- Release compilation and static metadata audit passed. No game was opened; the reported frozen-view behavior remains unconfirmed until this build is run.

## 0.152.4 - bind replay to the rendered camera

- Uses `PostProcessV2_Handler.mainCam`, the camera ULTRAKILL's render and portal callbacks actually consume, rather than assuming it is always the same reference as `NewMovement.cc.cam`.
- Ensures that camera is enabled during replay and restores its previous enabled state, transform parent, local pose and FOV when playback exits.
- Playback startup logs whether the player camera and render camera were the same object, plus the render camera's name and enabled state.
- Release compilation and static metadata audit passed. The game was not opened; this specifically targets the reported case where the displayed free-camera transform changes while the view stays frozen, but still requires in-game confirmation.

## 0.152.3 - replay input and camera controls

- Replaced the screen-space mouse conversion and repaint-only click polling with per-frame pointer capture and hit-testing in the replay panel's own IMGUI coordinate space. This targets the reported dead POV/free-camera buttons and adds a visible hover/pressed state.
- Replaced the timeline's implicit slider interaction with a manually captured drag control; timeline dragging cannot accidentally trigger a playback button.
- Controls now identify the active camera mode, and F/Enter/Esc guidance stays visible in free-camera mode. Toggling the pointer releases any captured timeline/button state.
- Free camera shows its position/rotation and logs sampled movement input. This distinguishes a camera-transform problem from a frozen native render output when inspecting a future run.
- Preserves the native game camera and its render pipeline. POV viewmodel clone remains intentionally hidden until its placement is verified, avoiding an unvalidated weapon model over the center of the screen.
- Research: Unity's scripting reference says `GUILayoutUtility.GetLastRect` is only reliable during Repaint, while Unity Discussions documents coordinate mismatches between `Input.mousePosition` and IMGUI's `Event.current.mousePosition`; Unity's Input System discussion also says IMGUI has no planned native Input System support. The replay UI now uses raw Input System pointer state but converts it into the panel-local coordinate space before hit-testing.
- Release compilation passed with zero warnings/errors. The game was not opened or installed, so runtime click, camera motion, overlay placement and replay visuals remain to be confirmed in-game.

## 0.152.2 - replay pointer controls

Replay controls read raw mouse release/position for POV, free camera, playback and exit buttons. Mode changes immediately release the previous HUD/viewmodel and set cursor ownership. The experimental first-person weapon clone is temporarily hidden because its positioning is not validated; recorded POV camera and HUD remain. Compilation passed; visual validation remains pending. Game was not opened or updated by this build step.


## 0.152.1 - replay camera, POV controls and playback stalls

- Preserves the native rendering services during replay scene suspension, including PortalManagerV2/PortalRenderV2. The native PortalManagerV2 LateUpdate rebuilds the rendering command-buffer view/projection data; disabling it could leave the displayed view frozen while recorded transforms and animation clocks kept advancing.
- Replay input reads Keyboard/Mouse devices independently of disabled gameplay action maps. Cursor ownership is resolved in the existing getter patch only while a replay is active, preserving normal multiplayer/menu behavior.
- Replay opens with its mouse and POV/timeline controls visible. **F** enters free camera and locks the mouse; **Tab** selects the next recorded player's POV; **Enter/Esc** toggles the pointer; **Space** pauses/resumes while the mouse is locked. Free camera uses WASD/QE, mouse look, Z/X roll, wheel FOV and Shift/Ctrl speed. In POV mode the camera follows the recording.
- Added a bounded background frame buffer. File reading, gzip decompression, JSON decoding and keyframe/delta reconstruction run on a worker that handles immutable DTOs only. Unity objects and scene changes remain on the main thread. Startup/seeking wait for buffered samples; cancellation never joins the worker on the render thread.
- Cached replay transform/renderer bindings. Static poses are applied when the sample changes rather than receiving identical transform/component operations every rendered frame. Moving poses retain interpolation. The viewer displays a buffering indicator if its next sample is not ready.
- Replay format remains **9** and network protocol remains **78**. No re-recording is required specifically for these camera/control fixes. Older files still retain their previously documented missing-data limits.
- Verification: Release compilation passed with zero warnings/errors; static metadata inspection found no missing method names among 136 Harmony targets. Hash comparison confirmed 147 source files unchanged across Networking, Enemies, Levels, Combat, Players and Voice. Core changes are the version number and a replay-only cursor branch. No game, automated tests, microphone or gameplay simulation was run. Visual camera/POV behavior and actual frame-time improvement still need in-game validation. This build was not installed into the game directory.


## 0.152.0 - replay loading and state playback rewrite

The 0.151.0 loader compared an Addressables scene key such as `Level 0-2` with the Unity scene name. In this installed game the Unity scene name can be a GUID; the log confirmed successful loads being retried instead of reaching playback. This release binds the single native load event and scene handle, waits for the game's loader/camera, and does not retry by guessing scene names.

- Replaced playback initialization, timeline rendering, first POV, actor presentation, free camera and indexed replay reading. Playback opens at the recorded camera/player position and starts the segment selected by the card. It no longer starts the viewer at the map's ordinary spawn while the recorded action takes place elsewhere.
- Models remain active between samples; they are no longer disabled/re-enabled every rendered frame. This preserves animator continuity. Player, enemy-bone, environment and event tracks share the saved sample clock. Timeline endpoints apply the final saved state.
- New **format 9** recordings include a keyframed/delta world-state track: room/prop activation, renderer visibility, and local transforms for objects not already covered by dynamic/bone pose tracks. Moving props/items and visibility no longer depend on replaying live room AI. Native world-space monitors remain visible while their interaction is suspended.
- Enemy prefab requirements are recorded and loaded asynchronously from the installed game's Addressables catalog before playback. Loading assets does not instantiate enemies or run their AI. Native meshes are matched by name and topology counts. No native game assets are included in this package.
- Basic recording now tracks spawned projectile visuals as well as enemies. New hitscan event presentation stores its recording-time ray origin/end rather than recasting that ray during playback. Multi-hit beams, weapon effects and particles are not claimed to be a complete lossless capture of the entire engine; FULL FX remains an optional, more expensive mode.
- Local movement flags, health, weapon identity and view are read at the capture sample. Low-FPS frames no longer cause the recorder to skip every sample indefinitely; the bounded disk queue still drops samples instead of blocking gameplay. Duration ends at the last accepted sample.
- Native POV HUD copies retain the actual health/weapon/style/stamina widgets and layout ancestors. Unrelated canvas children and camera-output RenderTextures are excluded to avoid a copied output buffer covering the replay.
- Added loading cancellation, corruption/size/timestamp checks, ownership checks and asynchronous resource cleanup. Playback remains offline and does not run a second combat simulation.
- The file reader accepts older formats 2-8, but they lack the new world baseline and resource manifest. The library labels them **LEGACY - PARTIAL SCENE DATA**. Missing old data cannot be recovered. A recording with one player does not contain a second player's match.
- Online protocol remains **78**. Hash comparison confirmed **147 source files unchanged** across Networking, Enemies, Levels, Combat, Players and Voice. The only Core edit is the version number; gameplay-room/AI/authority/progression logic was not rewritten.
- Verification: Release compilation passed with zero warnings/errors; static inspection found no missing method names in 136 Harmony targets. Nine existing replay files were inspected for headers/frame boundaries and initial/final data without playing them. No game, automated tests, Steam session, microphone or gameplay simulation was run. Runtime playback, visual completeness, seeking and resource loading still require in-game validation. This build was not installed into the game directory.

To use the new world-state track, install this build, enable recording with **F8** or **RECORD NEXT MATCH**, play an online match, stop recording and wait for the save to finish, then open **REPLAYS**. **Enter/Esc** releases the pointer; use the timeline, POV buttons, play/pause and speed controls. **FREE CAMERA** uses WASD/QE, mouse look, Z/X roll, wheel FOV, Shift/Ctrl speed. **F10** hides the replay HUD.

Design references: the original author's [state-based replay discussion](https://discussions.unity.com/t/released-ultimate-replay-2-0-next-generation-state-based-replay-system/807811), [Glenn Fiedler on snapshot interpolation](https://new.gafferongames.com/post/snapshot_interpolation/), [Auston Montville's Unity replay implementation account](https://www.gamedeveloper.com/programming/implementing-a-replay-system-in-unity-and-how-i-d-do-it-differently-next-time), and [Unity's Addressables scene-loading documentation](https://docs.unity.cn/Packages/com.unity.addressables%401.22/manual/LoadingScenes.html). These informed the design; no commercial replay package or forum code was copied into the mod.


## 0.151.0 - native HUD integration and replay scene readiness

- Uses copies of the installed game's HealthBar, HUD font and available weapon-panel artwork for the shared friend/status/next-level presentation. No native game assets are bundled. A neutral grey panel is used if the native background image cannot be located.
- Replay POV retains the cloned original player HUD with recorded health, available hard damage/stamina/rail/style, weapon icons and variation colors. Name and Steam avatar are separate from the left information panels. Missing recorded HUD data is identified instead of displaying the viewer's live stats.
- First-person weapon lookup matches the recorded name and alternate version against native owned/loaded weapon resources; it no longer substitutes an unrelated weapon. Clones remove gameplay scripts, physics and audio, and suppress Animator events. Recorded fire events drive replay-only recoil and visual shot effects; this is not a damage simulation or a complete recording of every native projectile effect.
- HUD/viewmodel selection updates before shot-event presentation. Unavailable weapon models do not repeatedly reconstruct every frame. F10 hides the replay HUD for clean camera takes.
- Friend health uses the native HealthBar hierarchy and native health text colors, with recorded/live names, weapon labels and correctly oriented Steam avatars. Asynchronous replay-avatar completions verify their current target. Recorded identities survive a participant leaving the room.
- Next-level cards show the next saved replay segment, or the game's declared live destination. Unconfirmed destinations and unavailable previews are explicit. Preview searches are throttled and do not change the host's selected map.
- Replay startup requires the actual active Unity scene to match the requested scene and the native player camera to belong to it. Existing pending loads are respected; bounded retries and a 90-second timeout remain. Loading failures restore replay ownership and reopen the replay panel. Corrupt frame headers/sizes report an error.
- Online transport, enemy authority, rooms, checkpoints, doors and level progression were not rewritten. Network protocol remains 78 and replay format remains 8. Older recordings cannot supply HUD/identity/effects they never captured.
- Verification: Release compilation passed with zero warnings/errors. Static metadata inspection found no missing method names among 136 Harmony targets; it does not prove overload compatibility or runtime patch application. No game, automated tests, microphone or gameplay simulation was run. This build was not installed in the game directory. Playback, artwork placement and multiplayer appearance still need in-game verification.


## 0.150.1 â€” replay loading recovery

- Fixed replay loading being left indefinitely on the loading box when `SceneHelper.PendingScene` was still owned by a menu/level transition. Replay now waits for that load to release, logs the target scene, issues the replay load only when safe, and retries a bounded number of times if SceneHelper silently drops the request.
- Loading now accepts the active Unity scene name as well as `SceneHelper.CurrentScene`, requires the scene to be loaded before looking for the player camera, and reports a specific timeout/error instead of remaining on the loading screen.
- A loading failure releases replay state and shows an in-game error; it no longer attempts a second automatic scene load while failing.
- Protocol 78 and replay format 8 are unchanged. The 0.149.1 format-8 reader fix and all 0.150.0 replay presentation changes are preserved.
- Compilation: zero errors/warnings; protocol checks pass. No game was run in this development pass.

## 0.150.0 Ã¢â‚¬â€ replay POV presentation, native friend HUD and next-level card

- POV now resolves the selected recorded player's camera, ViewRotation, FOV, health, hard damage, stamina, rail charge, style, weapon slot/variation/alternate and recorded weapon icon from the same timeline frame. Switching POV clears stale health, weapon and viewmodel state.
- Added a first-person replay viewmodel cloned from the official PlayerAnimations weapon viewmodels. Weapon changes rebuild it; recorded fire events add recoil and a muzzle flash without invoking gameplay authority, damage, AI or waves.
- Added a compact friend HUD built from a cloned native HealthBar slider and the native HUD font, with recorded health, weapon, Steam avatar orientation and dead state.
- Added POV identity/avatar presentation and replay identity capture. Old recordings without identity metadata show initials/placeholder rather than a broken avatar.
- Reworked the top-left BLOODLINK status panel into a compact grey semitransparent native-styled block. The status reports HOST/CLIENT/CONNECTING/REPLAY instead of incorrectly saying OFFLINE while connected.
- Added a next-level card using authoritatively available FinalRank/StockMapInfo/replay-segment data, with native level-preview sprites and explicit UNKNOWN/PREVIEW UNAVAILABLE states. It never loads a map, changes doors/checkpoints, or invents a destination.
- Seeks, POV changes and replay teardown clear the replay-only viewmodel recoil, friend cards, identity canvas and avatar requests. Replay effects remain separate from native scaled-time destruction.
- The native gameplay camera/render-target path is preserved; no Camera.Render, targetTexture replacement or native camera destruction was added.
- Replay file format remains 8 and network protocol remains 78. The 0.149.1 format-8 reader fix is preserved; old recordings without new identity metadata remain readable.
- Also tightened voice-fragment flag validation to reject undefined bits; the voice wire format is unchanged.
- Compilation: zero errors and zero warnings. Protocol checks pass. No game, microphone, Steam session or gameplay was executed; POV/HUD/viewmodel and loading behavior still require in-game validation. DLL was not installed in the game directory.

## 0.149.1 Ã¢â‚¬â€ replay format validation fix

- Fixed a writer/reader mismatch: 0.149.0 wrote file format 8, but its loader accepted only formats 2Ã¢â‚¬â€œ7 and incorrectly reported a combined format/protocol incompatibility.
- Added one current file-format constant shared by the writer and validator. Offline file compatibility is governed by the replay file format; stored network-protocol metadata is validated as a byte value rather than used as an online handshake requirement.
- Added a direct-loader check for recordings that are still finishing background writes, with a specific wait/REFRESH message.
- Existing completed 0.149.0 format-8 recordings can pass this corrected validation without changing or re-recording them. Unsupported future file formats still produce a separate explicit error.
- Read-only inspection of four existing recordings from 0-2, 0-3 and 0-4 confirmed their completion markers, frame boundaries/timestamps and initial gameplay JSON. This was file inspection, not playback in Unity.
- Build: zero errors/warnings. Game was not opened; visual playback, seeking and camera behavior remain unverified in-game.
- Network protocol remains 78. Use 0.149.1 on all peers for new online matches.


## 0.149.0 Ã¢â‚¬â€ integrated cinema camera and optional replay

The cinema camera is part of BLOODLINK and uses ULTRAKILL's native gameplay camera/render targets. It does not require Ultracam. Runtime compatibility has not been confirmed in a running game.

### Record a real co-op match, then choose camera takes

1. All players install 0.149.0 / protocol 78. Play the campaign normally together.
2. Press **F8** to enable recording on the machine that will save the replay. Initial scene/readiness loading is excluded; recording starts after the session is stable. Press F8 again when finished.
3. Leave the online room. Open **BLOODLINK > REPLAYS**, then **REFRESH** after the background writer finishes. Select a recording card to watch it offline. Segments from the same session are grouped across level changes.
4. **Enter or Escape** toggles the mouse for the timeline and controls. Use pause/play, 0.25x/0.5x/1x/2x speed, player POV or free camera. Player POV includes a reconstructed native HUD from recorded state; it is not a pixel-exact recording of the player's first-person view.
5. Free camera: **WASD**, **Q/E** vertically, **Z/X** roll, mouse look, wheel FOV, **Shift** faster / **Ctrl** slower. **F10** hides controls for takes. Use a screen recorder to turn the replay view into video. Select **EXIT** to return to the menu.

### Live cinematic camera

**F6** enters/exits a smoothed live freecam; **Escape** also returns to your player. It parks your own body and locks its gameplay input while the match continues. It does not grant invulnerability. Use F8 recording while both people play normally if you want later external shots of both players in action.

### Capture modes and performance

Recording is OFF by default, including one-time reset of legacy recorder settings. The REPLAYS page has recording controls and **CAPTURE: BASIC / FULL FX**. Basic prioritizes players, enemies, bones, doors and breakables. Full FX adds more meshes, lines and bounded particle snapshots, at a higher cost. Choose capture mode before recording.

Frames are sampled at up to 10 Hz and interpolated during playback. If a rendered frame exceeds 50 ms the recorder skips that sample; a bounded background queue handles JSON serialization, compression and disk writes. Stopping recording does not join the worker on the game thread; only completed files are exposed to the library. Capture can still reduce performance, especially FULL FX; this is not an FPS or full-fidelity guarantee.

Recordings are stored in `BepInEx/config/BloodlinkReplays` as replay data, not MP4. No VOIP audio is recorded. POV/HUD packets are presentation-only and cannot move or damage players. Game sounds and visual effects are reconstructed where recorded/resources are available; arbitrary scripts, all transient effects and exact first-person weapon presentation are not guaranteed.

### Playback isolation and validation

Playback is available offline. It uses the native camera, preserves the game's MRT setup, scopes native world/input/HUD state and restores it on exit. Native pause-menu input is excluded while cinema/replay owns the camera; the normal menu input-repair routine waits for ownership to end.

Release compilation: zero errors/warnings. Static Harmony target-name inspection includes the dynamic replay spawn targets. No game, microphone capture, automated tests or gameplay simulations were run. The complete F8-record / offline-playback / seek / POV / exit flow, visuals, sounds and performance remain unverified in-game. This release should be treated as experimental until those checks pass.


## 0.148.0 Ã¢â‚¬â€ louder, longer-range voice

- Increased voice minimum/full-volume distance from 2 to 30 game units and maximum distance from 200 to 2000, preserving positional voice and linear rolloff.
- Increased base PCM gain from 1.5x to 6x (+12 dB relative to the previous setting, before limiting). Existing global/per-player volume controls and zero-volume mute remain available.
- Kept the smoothed gain and soft peak limiter; expanded its gain-control range to accommodate both volume sliders. Loud input will enter the limiter and does not scale linearly in perceived loudness.
- Reduced wall attenuation from 0.6 to 0.9 and underwater attenuation from 0.72 to 0.9. Wall/water coloration remains, with higher cutoff frequencies for speech intelligibility.
- Reduced environmental echo wet mix while preserving the dry voice at unity. Distant enclosed speech retains more high frequencies over the expanded range.
- No changes to transport, room streaming, enemy synchronization or progression. Protocol remains 77; all peers should use build 0.148.0.
- Compiled/static inspection only; game and microphone were not run. Audibility, clipping/compression and preferred listening levels require confirmation in use.


## 0.147.0 Ã¢â‚¬â€ conservative enemy discovery optimizations

- Native EnemyIdentifier.OnEnable now invalidates the existing discovery cache after activation. The host can discover newly active enemies on its next normal 20 Hz snapshot tick rather than waiting up to the periodic 200 ms scan; clients also refresh candidates sooner.
- Client pending-replica checks run once per refreshed candidate generation rather than scanning the entire set every rendered frame. OnEnable invalidation covers reactivation of already-known objects; replica authority still enforces its normal controls.
- Added a reusable stable-identity/type index for exact matches, retaining the original full-search fallback and identity revalidation when hierarchies change.
- Reused temporary host candidate sets and animation-parameter lists. Returned parameter arrays remain independent for each snapshot.
- Prefab resource enumeration is shared only within a single rendered frame, reset on scene/session cleanup. No persistent negative prefab cache or change to prefab selection/type matching.
- Bound replicas no longer insert/remove unresolved-age entries every frame.
- Kept periodic fallback scans, inactive candidates, 20 Hz snapshots, spawn/fallback timing, death/despawn rules, replica visibility controls and all level/door/arena progression behavior.
- No frame-rate benchmark or runtime validation was performed. This reduces identified repeated work; it does not guarantee a specific FPS or eliminate all stutter. Game, microphone capture, automated tests and gameplay simulations were not run.
- Protocol remains 77; use build 0.147.0 on every peer.


## 0.146.0 Ã¢â‚¬â€ open microphone option

- Added OPTIONS > OPEN MICROPHONE (MICROFONE ABERTO in Portuguese), with a saved ON/OFF choice. Default remains OFF / push-to-talk.
- ON transmits without holding a key during a connected session, including menus, loading overlays and chat typing. It pauses while the game loses focus or a key binding is being captured. VOICE CHAT OFF stops transmission and playback.
- OFF restores the existing push-to-talk key. The unused key-binding button is disabled in open mode, and the voice status indicates the current mode.
- Open microphone is continuous transmission, not a voice-activity threshold. Windows PCM bandwidth therefore applies while the microphone is open, even during silence.
- No changes to gameplay, enemy synchronization, level streaming or the wire protocol. All peers should use build 0.146.0 / protocol 77.
- Release compiled with zero errors/warnings. No game or microphone capture was run; in-game behavior remains to be checked.


## 0.145.0 Ã¢â‚¬â€ voice playback and avatar orientation

- Windows microphone capture now sends 24 kHz mono PCM16 in 20 ms, single-fragment frames. This removes IMA ADPCM quantization from the Windows path. Steam-selected capture retains the native Steam voice codec; older ADPCM decoding remains available.
- Added bounded PCM packet reordering with a 60 ms wait, short-loss fading and stale-backlog limits. Playback starts with 120 ms of PCM (or the callback size plus one packet when larger), supports short PTT phrases, fades underruns and smooths gain. This trades a modest playout delay for stability; sustained packet loss still affects speech.
- Removed continuous tanh distortion. Normal speech remains linear with a soft limiter only near overload; default playback boost is 1.5x instead of 2x.
- Smoothed environmental volume, cutoff, spatial blend and wet-mix transitions. Echo delay stays fixed to avoid changing-delay artifacts; underwater and occlusion effects remain.
- Voice packet serialization uses direct bounded byte arrays, reducing stream/writer allocations without changing gameplay replication.
- Corrected Steam avatar UV orientation in teammate badges and roster cards without altering shared textures.
- No changes to room streaming, arena logic, enemy synchronization or enemy recovery in this release. The main plugin change is its version string.
- Windows PCM uses roughly 48 kB/s per speaking player before transport/relay overhead. No external codec DLL is required.
- Protocol 77: update all peers to 0.145.0.
- Release compilation/static inspection only; no game launched, microphone captured, automated tests or gameplay simulations executed. Audio quality, device behavior and avatar appearance require runtime confirmation.


## 0.144.0 Ã¢â‚¬â€ grounded enemies and teammate badges

- Added host-side safe-ground recovery for grounded NavMesh enemies detected falling away from the map. Flying enemies, V2 and bosses are excluded.
- Added recent-path checks against closed native doors for those grounded enemies.
- Reduced teammate name size, changed the name color to cyan, and displayed health in parentheses.
- Added a translucent world-space teammate badge with the Steam avatar beside the name; no crown.
- Includes the 0.143.0 arena watchdog and previous voice/slash-command features.
- Protocol remains 76. Use the same build on every peer (Steam lobby compatibility also checks build version).
- Release compilation and package verification only. These gameplay and visual changes have not been validated in a running game.


## 0.143.0 Ã¢â‚¬â€ host arena integrity watchdog

- Added continuous host-side combat gate monitoring through native ActivateArena activation, Door.Lock, forced Door.Close and combat DoorController closure. No campaign-level number allowlist is used.
- Builds encounter ownership from arena enemy seeds, linked waves, health waves, nextEnemies/toActivate, activateOnDeath and known persistent activation targets. Tracks inactive future waves and merges groups that reuse doors.
- Rediscovers active combat gates every 2 seconds; checks completion every 0.5 seconds. Requires confirmed host deaths and 3 seconds of stable completion, with no tracked pending wave/spawn/end callback. Missing, hidden or unloaded enemies do not become invented kills.
- Repairs blocked combat gates through native Unlock/Open and existing door synchronization. Failed native gate operations are retried with a 5-second backoff. Explicit skull-key puzzles retain their native key requirement; /abrir portas remains the manual override.
- Expanded wave count repair to nested enemies, linked wave components and confirmed boss deaths without treating health-zero or scripted phase hiding as completion. V2 4-4 chase knockout is not final death.
- Broadcasts a scene-scoped red BLOODLINK system notice to the party when watchdog recovery releases a room.
- Watchdog state resets with scene/session state. No scans of all objects each frame; scene discovery and room-local checks use bounded intervals.
- Protocol 76: all peers must update. Build and static review only; no game, microphone capture, automated tests or gameplay simulations run.

This is component-based coverage, not a claim that every level or custom boss script has been proven. Unlinked scripted spawns, custom blockers without native Door ownership, scene reload epochs and unknown death sequences require level-specific/runtime validation. The watchdog does not force an exit or bypass every puzzle merely because the visible room is empty.


## 0.142.0 Ã¢â‚¬â€ slash commands

Type commands into the room chat (Enter by default):

| Command | Action |
|---|---|
| `/help` or `/ajuda` | List commands. |
| `/abrir portas`, `/open doors`, `/opendoors` | Unlock/open active room doors, including skull locks. Uses the floor GoreZone bounds when available, otherwise nearby doors within 35 m and 12 m vertically; hard limit 80 m. Opens native Door components; does not delete arbitrary walls. |
| `/godmode`, `/god` | Toggle invulnerability; accepts `on` or `off`. Host-authoritative damage also respects this flag. |
| `/noclip` | Toggle native noclip; accepts `on` or `off`. |
| `/fly`, `/voar` | Toggle native flight; accepts `on` or `off`. Mutually exclusive with noclip. |
| `/heal`, `/curar` | Restore your health to the lobby maximum; does not revive a dead player. |
| `/killall`, `/matartodos` | Kill active ordinary enemies within 80 m of the requester. Bosses and scripted boss identifiers are excluded. |
| `/cheats on`, `/cheats off` | Host only: allow/revoke commands for clients. Client permission starts OFF for each session. Revocation turns off their active modes. The host can always use commands. |

Local modes use native ULTRAKILL cheats. Movement respects the game's bindings; chat/menu input pauses their movement. Arena and fall recovery do not fight authorized noclip/flight. These modes are cleared on level changes; godmode can persist through the session. Disconnect removes mod-managed cheat modes. Commands mark gameplay as assisted/cheated rather than hiding cheat use from ranking.

World commands execute on the host; clients cannot supply arbitrary player IDs, object paths or method calls. Rate limits and fresh living player/scene checks apply. Commands/replies are not posted as ordinary lobby chat messages.

Protocol 75: all players must use 0.142.0. Release build/static inspection only; no game or automated tests executed. Room bounds, skull-door behavior and multiplayer movement still require runtime verification.


## 0.141.0 Ã¢â‚¬â€ authority, health waves and audio

- Added host commits and late-join history for ActivateNextWaveHP, including the 4-4 health-triggered boss transition. Clients no longer advance it independently.
- Wave repair includes activated native DeathMarker slots alongside confirmed enemy deaths (0-4). Missing/inactive enemies never count as kills.
- Client-authored enemies awaiting host ownership have their AI suppressed and visuals/colliders withheld until matched. Authored objects and hierarchy identities remain intact.
- Legacy remote enemy targets now use the remote player's aim point, ground state and validity. Active melee attacks are discovered after a late join; melee samples use capsule-centred player positions.
- Remote world sounds use the receiver's native SFX mixer. Client roster cards now include per-player voice sliders.
- Incoming voice has 2x gain with soft limiting. Voice sliders above 100% apply in PCM instead of relying on Unity AudioSource volume. Idle buffer recovery respects mute.
- Reworked the microphone indicator with an outlined capsule/cradle; idle is no longer shown as muted.
- Removed repeated empty-enemy scans each frame. Added a static level interaction inventory tool, without claiming complete easter-egg coverage.
- Built and inspected statically only: no game, microphone capture, automated tests or gameplay simulations were run. Gameplay, full 0-4/4-4 completion and all-level coverage remain unverified.
- Protocol 74: all peers must update to this build.


## 0.140.0 Ã¢â‚¬â€ voice routing, per-player mixer and host roster

- Added a per-player incoming-voice slider to each host roster card (0Ã¢â‚¬â€œ200%). The setting is applied to that player's decoded voice immediately.
- Added a Windows playback-device selector for incoming voice. Selecting a device changes the Windows default render endpoint and resets Unity audio; the original endpoint can be restored from the same dialog. The game's own audio follows the selected endpoint.
- Added microphone status artwork to player cards: crossed microphone while idle/muted, green unmuted microphone while that player is speaking. Local voice-disabled state is shown in red.
- Joining a room now switches the BLOODLINK panel to the host screen as soon as the welcome/connection completes.
- Added output-format diagnostics and fallback handling for playback endpoints and the sender underwater flag.
- Protocol remains 73; 0.140.0 is wire-compatible with 0.139.0/0.139.1.

Compilation and offline protocol checks passed. No game, Steam session, real audio device or gameplay was run in this development pass. Verify the per-player slider, Windows endpoint switching and host-tab transition in a two-account session.

## 0.139.1 Ã¢â‚¬â€ push-to-talk after microphone test

- Fixed the microphone test leaving its capture device open and hiding the real PTT level. Starting PTT now releases the test monitor first, the live meter follows the actual capture, and a new test restarts on the selected device.
- Push-to-talk is no longer blocked while the BLOODLINK options panel is open, so holding V can verify the same input used in-game; chat typing and loading overlays still block it.
- The microphone status now distinguishes voice-off, no co-op session, testing, and active PTT instead of showing an unexplained 0%.
- Underwater fallback now also honors the sender's underwater flag when player snapshots are temporarily unavailable.
- Protocol 73 is unchanged: 0.139.1 is wire-compatible with 0.139.0.

Compilation and offline protocol checks passed. No game, microphone capture, Steam session or gameplay was run in this development pass.

## 0.139.0 Ã¢â‚¬â€ enemy parity, 0-4 waves and boss encounters

- Replica bodies now keep every non-projectile Rigidbody kinematic while alive, including arms, legs, wings and boss attachments; native hurt/death/gore references are prepared even when the replica was constructed inactive. This stops enemies and bosses from flying apart on clients.
- Added generic particle/light presentation sync for enemy effects, plus V2 `hookIgnore` synchronization, while retaining the Streetcleaner fire adapter.
- Wave completion repair now counts actual `EnemyIdentifier` slots instead of `transform.childCount`, so 0-4 Wave 2 and rooms with non-enemy bookkeeping children unlock correctly.
- Encounter anchors are captured for bosses without locked doors, respawns prefer the encounter anchor, and players who leave an active encounter are returned inside instead of leaving the boss to chase them through walls.
- Jump pads, launch-pad velocities and Whiplash pulling are recognized as authored traversal; fall recovery is suspended during V2's scripted 4-4 chase, slide and transition phases.
- Protocol 73: host and clients must use 0.139.0 or newer.

Compilation and offline protocol checks passed. No game, Steam session or gameplay was run in this development pass; two-account validation of 0-4, 4-4 and the first boss is still required.

## 0.138.0 Ã¢â‚¬â€ voice recovery and secret support

- Reworked voice capture around 40 ms independent ADPCM frames, with automatic Windows default/Steam fallback, legacy + Input System push-to-talk handling, a live microphone test while choosing an input, audible 2D fallback while snapshots rebuild, and first-frame/error diagnostics.
- Fixed secret-code and elevator double routing: authored ControllerPointer/Button events that target typed mechanisms are no longer committed by both WorldInputSync and NativeMechanismCoordinator.
- Added host-authoritative synchronization for every SecretMissionPit: normal secret missions, half discoveries, Prime Sanctum unlocks and late-join baselines invoke the native method locally so each player updates only their own save.
- Soul-orbs now use stable hierarchy identity instead of the runtime-assigned StatsManager number; client pickup requests retry and destroyed native orbs count as successful pickups.
- Added playable secret levels 0-S, 1-S, 2-S, 4-S, 5-S and 7-S to the host map catalog, session rules and map previews.
- Protocol 72: host and clients must all update to 0.138.0.

Compilation, the offline protocol/ADPCM checks and static review passed. No game, microphone capture, Steam session or gameplay was run in this development pass; in-game validation with two accounts is still required.

## 0.137.0 Ã¢â‚¬â€ microphones and independent exploration

- Added an in-game microphone selector with Windows devices, Windows default and Steam default.
- Added selected-device capture, independent ADPCM voice frames, saved selection and input-error feedback.
- Separate room-only triggers from global puzzle activation latches.
- Track room interest through activators and doors; protect occupied floors and predicted client loading.
- Send current room states to joining players.
- Start ready late joiners independently; resume scene loads deferred by another native load.
- Isolate snapshot sections so an optional replica failure cannot prevent START.
- Protocol 71: host and clients must all update to 0.137.0.

Compilation and static review only. No game, microphone capture, automated tests or simulations were run. Map-specific behavior and voice devices still require runtime confirmation.

Other experimental builds will be available on [GitHub](https://github.com/dedneves/Bloodlink).
## 0.136.0 Ã¢â‚¬â€ Steam voice and progression update

- Removed replay recording, playback, replay UI, camera streaming and related input hooks from this build.
- Added Steam push-to-talk voice chat (hold V), configurable key, incoming volume and proximity mode.
- Added underwater filtering, wall/distance muffling and stylized open-area echo.
- Recognize authored player teleports instead of clamping them as invalid movement; added handling for the collider-free fade-triggered outro in 4-4.
- Suspend locked-encounter recovery during V2's scripted chase/descent and protect exit approaches.
- Observe wave membership before death/reparenting; retry level-exit requests while inside the exit trigger.
- Replicate Streetcleaner native flame particles, light, audio and aim; prepare references used by replica death callbacks.
- Forward supported authored world buttons/pointers through host validation; preserve personal weapon pickup copies.
- Includes the intervening item, mechanism, prop-physics and enemy-presentation changes since 0.123.0.
- Network protocol 70: all participants must update together.

Validation: compilation and static review only. Voice/gameplay, the reported gray effect, full 4-4 compatibility and all level-specific easter eggs remain unverified in-game. This release does not claim complete support for every game event.

Other experimental/test builds will be available on [GitHub](https://github.com/dedneves/Bloodlink).

## 0.123.0

- Added Steam room chat with native HUD font, configurable opening key and scrollable 100-message history.
- Rebuilt chat styling with chamfered borders, a blue-grey translucent background and compact input footer.
- Added fast terminal opening/closing animations and a 2.8-second message display time.
- Fixed typed draft visibility and restored gameplay controls when closing chat.
- Added Enter interception in OptionsManager to prevent the fullscreen shortcut conflicting with chat.
- Added red BLOODLINK notices for joins, departures, encounters, recovery and checkpoints.
- Extended recovery to wave-only arenas and delayed door locks; added navigable-route checks and door geometry fallback.
- Validate client encounter destinations before sending recovery instructions.
- Additional experimental/test versions will be available at https://github.com/dedneves/Bloodlink.

Latest multiplayer changes require in-game verification with two Steam accounts.



## 0.122.0 - Steam Edition

- Migrate the Thunderstore edition to the Facepunch.Steamworks library already supplied by ULTRAKILL.
- Add Steam public lobby search, numeric lobby codes, Steam overlay invitations and Steam Networking Sockets P2P transport.
- Validate lobby/build membership and passwords before the gameplay handshake; bind client profile identities to authenticated Steam peers.
- Bound receive work, fragment reassembly and outbound queues; prioritize realtime/combat traffic, discard stale realtime updates and use NoNagle for outgoing packets.
- Remove EOS, Unity Relay, LAN/direct IP transports and their distributed runtime libraries/configuration.
- Preserve existing gameplay synchronization and Museum UI changes.
- Protocol 63. All players must use this exact Steam Edition build.
- Experimental: offline checks completed; two-account Steam lobby/gameplay validation is still required.
- Future experimental and test versions will be available at https://github.com/dedneves/Bloodlink.

## 0.121.2

- Refresh distribution metadata and installation instructions for the current BLOODLINK menu, public P2P room browser, unified room-code entry and local networking.
- Include the Museum chess monitor layout fix from 0.121.1 and host-confirmed teammate blood effects from 0.121.0.
- Future experimental and test versions will be available on GitHub: https://github.com/dedneves/Bloodlink. Check the repository for test-build availability and updates.
- Network protocol remains 62. All players must use the same build and protocol.

## 0.121.1

- Fix overlapping Museum chess monitor controls. Clone the native Start New Game button into the correct main content window instead of a White/Black selector subpanel.
- Fit VS PLAYER, VS BOT, promotion and a separate match-status row inside the actual monitor bounds. Hide replaced native content, clip overflow and keep the original ELO/settings popup accessible through the settings button.
- Preserve the monitor's original Canvas and input handling; protocol remains 62.

## 0.121.0

- Show the native explosive body-blood burst on confirmed teammate hits, including cosmetic hits when friendly fire is disabled. Friendly-fire damage remains controlled by the host option.
- Replicate a host-confirmed blood event before health changes, avoid a duplicate health-loss burst, and keep cosmetic blood from granting healing.
- Reuse the native gore pool and respect the blood-enabled setting. Models are not destroyed by cosmetic hits.
- Protocol 62: all players must update together.

## 0.120.3

- Fix JOIN showing a code-only hint instead of public P2P rooms. Code-based hosting now uses the P2P directory for browsing; explicit local networking keeps LAN discovery.
- Entering a room code no longer changes the Host connection preference. Refresh the browser when returning from LAN discovery and label the active directory clearly.
- Protocol remains 61.

## 0.120.2

- Unify room-code entry: automatically recognize short Relay codes and longer P2P room IDs independently of the Host connection selection. Normalize Relay codes while preserving P2P ID case.
- Keep optional P2P room passwords in the shared modal and retain Relay codes on joined clients for copying/sharing.
- Protocol remains 61.

## 0.120.1

- Simplify JOIN to search, refresh, join-by-code and the room list. Remove the EOS/Internet, LAN/IP, EOS Room ID, Retry, Leave Room and Join via IP buttons; use the freed space for rooms.
- Rename connection methods to P2P, Local Network and Code Connection. Keep existing transports and select room-code entry according to the configured method.
- Protocol remains 61.

## 0.120.0

- Add Epic Online Services as the default internet connection: EOS Connect device sign-in, indexed public lobbies, room-list join, and EOS P2P with relay fallback. Preserve LAN/IP and optional Unity Relay.
- Add public/password-protected rooms and unlisted EOS rooms accessible by room ID; keep EOS Game Client configuration outside tracked source.
- Transport the existing Bloodlink protocol through bounded EOS packet fragmentation/reassembly, separate reliable/realtime queues, lobby-member validation, connection handshake and cleanup.
- Include official EOS SDK 1.19.2.1 Windows x64 runtime, managed bindings and notices.
- Protocol remains 61. Both players need this build to use EOS.

## 0.119.1

- Fix dark and immobile Museum chess arrival: run the native entrance PlayerActivator and OnLevelStart events before teleporting, so player/camera controls, HUD and Museum lights initialize normally.
- Release completed READY input capture before native activation to avoid restoring the entrance pit lock afterwards.
- Keep protocol 61.

## 0.119.0

- Add NORMAL / CHESS game modes. Chess selects the native Museum, automatically confirms readiness after load, requests host-approved positions beside the chessboard, and starts the existing player-versus-player session.
- Remove UDP port and bind-adapter fields from the interface; existing network defaults remain available in configuration.
- Default the mod interface to English; add persistent English / Brazilian Portuguese selection in Options, including terminal controls, readiness, spectator HUD and chess controls.
- Add pooled native blood effects on teammate health loss and a visible V1 death collapse with pose restoration on respawn.
- Network protocol 61: all participants must update together.

## 0.118.2

- Hide level synchronization in the main menu and confirm menu readiness automatically.

## 0.118.1

- Show READY only after native loading finishes and the campaign player is available.
- Release the terminal Canvas and pointer ownership during scene loading.

## 0.118.0

- Remove the runtime mouse-click test screen, F8 shortcut and test counters.
- Render level synchronization in the native Canvas style with the game's copied buttons, white sliced border and translucent black background. Put READY and MENU side by side, with MENU on the right.
- Preserve transition cancellation and disconnect actions. Keep pointer ownership while switching between the sync card and session menu, and restore underlying input states when nested UI locks end.
- Validation: 47 readiness checks and 108 terminal/network checks; build has zero warnings/errors. Protocol remains 60.

## 0.117.2

- Deliver native Unity pointer enter/down/up/click/drag/scroll events from the terminal's own late input pump, using device state instead of UI action callbacks. Gate the opening mouse press until release and prevent duplicate click delivery.
- Add an F8 isolated test with one native button, separate direct-event and real-mouse counters, and pointer target diagnostics. The real mouse counter must be verified in the running game.
- Add 11 isolated press/release regression checks. Protocol remains 60.

## 0.117.1

- Give the native terminal its own InputSystemUIInputModule and independent default UI actions, isolating pointer/click input from disabled gameplay action maps. Pause and restore the game's EventSystems while the panel owns input.
- Explicitly enable cloned buttons and image raycast targets; keep copied TMP labels from intercepting pointer hits. Log initial input state and the first three click targets for diagnosis.
- Protocol remains 60.

## 0.117.0

- Complete the native terminal navigation: vertical home panel, three Host columns, the requested thumbnail/arrows/map-name order, real selection lists, host-only player actions, and a full-width LAN browser.
- Block pointer and keyboard interaction behind modals, focus their inputs, preserve validated colors, validate connection input, and display errors inside the dialog.
- Cache thumbnails from the native scene, filter mission choices against the shipped Addressables catalog, and add explicit V1 loading/retry feedback, zoom and rotation controls.
- Use the native button's hover alpha and fade duration. Default panel opacity is 50%; custom opacity and text size remain configurable. The removed red header line stays removed.
- Add a host-controlled 50%-150% player-speed rule with restoration on disconnect and share full room rules for accurate client UI. Protocol is now 60; all players must update.
- Remove the retired multiplayer IMGUI page methods. Native widgets retain the game's sprites, font and opening effect.

## 0.116.1

- Remove the red header line and lower default panel opacity to 68%. Reduce card opacity so stacked panels remain translucent. Migrate the previous default without replacing custom opacity settings.
- Fade the native button's black fill and white outline together on mouse hover, including while selected; restore opacity on pointer exit.
- Add a visual V1 armor/detail/light palette using native cloned buttons, and align room names, map details, player counts and response times in separate columns.
- Protocol remains 59.

## 0.116.0

- Replace the multiplayer panel with a persistent Unity Canvas. Clone complete native ULTRAKILL MUSEUM buttons, including their sliced images, TMP font, hover states and opening effect. Hide and restore the original menu when opening and closing Bloodlink.
- Add the HOST/JOIN/OPTIONS/CLOSE landing page, Host columns, native map thumbnails, LAN room filtering, password/code/IP modals, and a larger interactive V1 preview loaded from the game's own player prefab.
- Add Steam profile exchange and avatar/profile cards, host kick controls, room map/response-time metadata, and saved panel opacity/text size settings. Steam account details are display metadata, not authentication.
- Preserve UI input while blocking gameplay actions and restore each action map when closing. Stop the panel before loading the selected level.
- Network protocol is now 59. All players must update together.

## 0.115.0

- Begin the SmileOS 2.0 interface refactor with a dedicated HOST/JOIN/OPTIONS/FECHAR landing menu, a responsive three-column Host screen, and white-on-black panel styles with red accents and inverted button hover.
- Preserve existing LAN, Relay, room rules, mission loading, V1 customization, and diagnostics flows while rearranging the navigation.
- Protocol remains 58.

## 0.114.10

- Fade the white BLOODLINK border to 65% opacity on mouse hover alongside the background.
- Protocol remains 58.

## 0.114.9

- Make BLOODLINK's background fully black at rest and fade to 65% opacity only on mouse hover. Restore opacity on pointer exit and whenever the button reopens; keep the border and text opaque.
- Enable the native HudOpenEffect with a fresh full-scale cache and reveal BLOODLINK at its turn in the menu opening sequence.
- Protocol remains 58.

## 0.114.8

- Style the native BLOODLINK button with a black fill at 65% opacity, the native MUSEUM white sliced border and white PLAY-font text. Keep the border opaque independently of the background.
- Protocol remains 58.

## 0.114.7

- Rebuild the native menu integration from the shipped scene's LeftSide/Continue and LeftSide/Credits objects. Split the original 420x70 MUSEUM slot into MUSEUM (180.4), a 10-pixel gap and BLOODLINK (229.6), preserving the top and left edges.
- Clone the native PLAY image, sliced frame and TMP font. Clear the copied single-player click actions, register the button in the menu opening sequence, disable copied gamepad focus/opening effects and support controller navigation.
- Add 113 offline geometry regression checks. Protocol remains 58.

## 0.114.6

- Preserve the individual button visual roots when the menu has no shared Unity LayoutGroup, preventing the common menu container from being mistaken for both buttons.
- Protocol remains 58.

## 0.114.5

- Find exact visible PLAY/START and MUSEUM buttons across the loaded menu scene, including controls hosted outside MainMenuAgony.mainMenu. Select their shared visual/layout roots and log their hierarchy paths for diagnosis.
- Protocol remains 58.

## 0.114.4

- Fix BLOODLINK menu placement by identifying the exact PLAY and MUSEUM labels, cloning the complete native PLAY visual root, and inserting it beside the resized MUSEUM root.
- Protocol remains 58.

## 0.114.3

- Put the cloned native START button directly into the menu layout beside MUSEUM. Honor horizontal layouts and create a two-button row when the menu stacks buttons vertically. Apply MUSEUM width through LayoutElement preferred/minimum width so the native layout respects the change.
- Protocol remains 58.

## 0.114.2

- Fix main menu discovery to locate loaded START and MUSEUM buttons even when they are outside MainMenuAgony.mainMenu children. Reuse START visuals and font for BLOODLINK, shift and resize MUSEUM, and remove the unwanted lower-screen IMGUI button.
- Protocol remains 58.

## 0.114.1

- Replace the separate multiplayer menu tile with a BLOODLINK button cloned from the native START button, preserving its font and visual layout. The button opens the existing Bloodlink panel. Narrow and shift the MUSEUM button left to make room beside it.
- No network protocol change; protocol remains 58.

## 0.114.0

- Add museum chess VS PLAYER alongside VS BOT, with host-authoritative seats/turns, native legal moves, selectable promotion, ordered history and resync. Host is white; the guest is black; additional players spectate.
- Recover players across the closed gate plane, including curved approaches and sliding doors. Capture closed blocker geometry and refresh anchors for new boss encounters even when an earlier door remains locked.
- Make Restart Checkpoint recover living players as well as respawn dead players. Clients request a host-selected encounter/checkpoint destination; movement authority explicitly permits recovery. Do not restart the shared scene or arena music.
- Replace continuous global projectile discovery with lifecycle registration and one initial scan. Send enemy projectile snapshots at 20 Hz with existing swept hit checks and interpolation. Reuse local weapon references and avoid unused host projectile request serialization.
- Exclude dedicated projectile/chess objects early from generic scene mutation tracking.
- Protocol 58: every participant must update. No runtime reflection added.
- Verified by build, codec/policy checks and local UDP sessions. Museum panel layout, native chess visuals, arena geometry and actual FPS still require in-game validation.

## 0.113.2

- Preserve reliable native hit effects independently of newer enemy pose/health snapshots; replay blood and dismemberment using the original limb, force and explosion flags.
- Publish fatal hits after native damage completes instead of sending a bare death ahead of their gore event. Late impacts can affect existing corpses without restoring their health or AI.
- Queue impacts until the replica resolves, with a bounded per-enemy backlog and one-time consumption. Protocol remains 57.
- Automated build/protocol regression tested; visual blood and gib behavior still requires an in-game retest.

## 0.113.1

- Keep replica AI disabled after death; cancel pending local AI invokes/coroutines when taking ownership and suppress replica animation attack events.
- Complete the native body death when an authoritative death has already marked the identity dead but the body has not entered its death state. Completed corpses do not replay death callbacks.
- Protocol remains 57. Tested with automated regression checks; the reported encounter still requires an in-game retest.

## 0.113.0

- Client-initiated campaign exits are validated by the host and applied to the party, including the elevator's second pit and continue request.
- Exit falls and scene transitions no longer trigger out-of-bounds recovery; abandoned solo position offsets are disabled for co-op transitions.
- Arena recovery uses host-selected floor positions and actual locked gates, with bounded periodic checks and retry after room activation.
- Enemy deaths are host-authoritative, sent reliably and scoped to their source map. Older damage packets cannot override newer health/phase snapshots.
- Suppress live client enemy physics/controllers while retaining confirmed native corpse handling.
- Add a conservative wave verifier for identifiable ordinary enemies; bosses, special deaths and missing/inactive objects are not force-counted.
- Protocol 57; all players must update. No runtime reflection added.
- Verified by build and local protocol/UDP regression tests. Unity scene geometry, elevator presentation and every boss encounter still require in-game testing.

## 0.112.5

- Internal maintenance release: production code now uses direct, compile-time typed access to ULTRAKILL and Unity Gaming Services members instead of runtime reflection.
- Rebuilt and repackaged with the current runtime libraries. Plugin build remains 0.112.0; network protocol remains 56.
- No intentional gameplay, UI or synchronization changes. Every player must use the same plugin build and protocol.

## 0.112.4

- Thunderstore package version bump for a new upload; plugin build and network protocol are unchanged (0.112.0 / 56).

## 0.112.0

- Initial Thunderstore packaging of the existing 0.112.0 build, protocol 56.
- Added the required root metadata and full third-party license notices.
- Co-op connections through direct IP/LAN and Unity Relay.
- Player, enemy, combat, object and progression synchronization.
- Encounter-aware respawn recovery and protection against room optimization unloading multiplayer areas.
- Optional host-controlled friendly fire for weapon fire and punches.
- Compact teammate HUD with a raised white portrait frame and red health bar.
- Interactive V1 customization and spectator support.
- Packaging includes runtime libraries and the required scene-lifecycle configuration.

This package remains experimental; not all campaign encounters have been validated in multiplayer.




