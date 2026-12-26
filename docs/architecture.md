# Cardbash architecture

Cardbash runs a Godot scene tree on each peer. Peer 1 simulates the match on either the dedicated server or the LAN host. Other players send input and draft choices to the host. Each graphical client draws its own HUD from replicated state and messages. For setup and controls, see the [project README](../README.md) and [player guide](player-guide.md).

## Scene and state ownership

Opening the project starts `Main.tscn`. Its root runs `SceneManager`, which swaps the menu, deck builder, lobby, and game scenes. Its `NetworkManager` child stays alive through those transitions, owns the connection and roster, and admits authenticated players up to the configured seat limit. The listen host occupies one seat. The dedicated server has no avatar. A roster entry (`Player`) carries peer ID, username, team, ready state, and deck selection. A `PlayerCharacter` exists for the duration of a match and holds the combat state. [Main scene](../Scenes/Main.tscn) · [SceneManager](../Scripts/Scenes/MainMenu/SceneManager.cs) · [NetworkManager](../Scripts/Scenes/Lobby/NetworkManager.cs) · [Player](../Scripts/Player.cs)

```mermaid
flowchart TD
    Main[Main / SceneManager] -->|retains| Net[NetworkManager and player roster]
    Main -->|opens| Game[Game scene / GameManager]
    Game -->|creates| Flow[GameFlowController]
    Flow -->|requests draws and offers| Draft[CardSystem and RoundRewards]
    Flow -->|evaluates teams| Mode[LastTeamStandingMode]
    Game -->|spawns and tracks| PC[PlayerCharacter]
    Draft -->|applies picks to| PC
    PC -->|owns| Comp[Abilities, stats, health, movement and inventory]
    Game -->|provides| Spawner[GlobalAbilitySpawner]
```

`GameManager` connects the arena scene, both multiplayer spawners, team membership, score, draft, rewards, safe zone, and HUD. `GameFlowController` decides when each system runs. `LastTeamStandingMode` evaluates whether combat has ended, while `ScoreSystem` owns the team totals. [Game scene](../Scenes/Game.tscn) · [GameManager](../Scripts/Scenes/Game/GameManager.cs) · [GameFlowController](../Scripts/GameSettings/GameFlowController.cs) · [TeamSystem](../Scripts/GameSettings/TeamSystem.cs) · [ScoreSystem](../Scripts/GameSettings/ScoreSystem.cs)

## Lobby to first draw

1. **Resolve content.** The host merges the shipped card configuration with local overrides from `user://card_custom_config.json`. The lobby sends the merged JSON and SHA-256 hash to clients. Each client applies the configuration before loading deck choices and enabling ready. Saving host edits or admitting a player clears readiness. [Base configuration](../Config/card_base_config.json) · [GameplayConfigManager](../Scripts/GameSettings/GameplayConfigManager.cs) · [LobbyManager](../Scripts/Scenes/Lobby/LobbyManager.cs)
2. **Commit the lobby.** Start requires a selected deck and ready state for every player. The server validates the owner’s settings and requires acknowledgements for the current configuration and arena before starting. During loading it closes admission and allows 15 seconds for the scene and avatar barriers. A timeout returns control to the lobby. The visible defaults are three draws, 100 points to win, 15 per round win, and 10 per enemy kill. Code constructing `GameModeSettings` directly starts with two draws and zero for all three point fields. [Lobby scene](../Scenes/LobbyScreen.tscn) · [GameModeSettings](../Scripts/GameSettings/GameSettings.cs)
3. **Create the match.** The host sends the settings and all peers open the game scene. The host waits for every scene to load before choosing unobstructed spawn positions and spawning characters from the roster. It waits again until every peer has all characters, then initializes server stats and starts the flow controller. When investigating a match stuck in `Loading`, check which of these two acknowledgements is missing. [SceneManager](../Scripts/Scenes/MainMenu/SceneManager.cs) · [GameManager](../Scripts/Scenes/Game/GameManager.cs)

```mermaid
sequenceDiagram
    participant H as Host
    participant P as Each peer
    H->>P: Open game with match settings
    P->>H: SceneLoaded
    Note over H: Wait for the full roster
    H->>P: Spawn characters with decks and teams
    P->>H: AcknowledgeLoad with avatars after all characters exist
    Note over H: Initialize stats and begin round one
    H->>P: Publish Draft phase and send private hands
```

## Decks, cards, and draft authority

`GlobalCardManager` exposes catalogs keyed by effect GUID. A saved deck in `user://decks.json` records card GUIDs and counts. Unknown cards survive loading and saving as unavailable entries, and the lobby disables those decks. The same GUID connects a hand entry to its card and runtime factory. Ability definitions resolve through `AbilityManager`, including custom GUIDs configured with the `fireball` behavior. Item cards create items through `ItemManager`. Round rewards have their own catalog and selection rules. [GlobalCardManager](../Scripts/Cards/GlobalCardManager.cs) · [Deck](../Scripts/Cards/Deck.cs) · [AbilityManager](../Scripts/Abilities/Core/AbilityManager.cs) · [ItemManager](../Scripts/Items/ItemManager.cs)

```mermaid
sequenceDiagram
    participant F as GameFlowController
    participant C as Host CardSystem
    participant U as Player HUD
    F->>C: Begin one draw
    C->>U: Private hand and draft number
    U->>C: Submit chosen GUID and draft number
    Note over C: Validate sender, current hand, and eligibility
    Note over F,C: Wait for all nonempty hands
    F->>C: Apply accepted picks
    F->>F: Begin next draw or start combat
```

The host samples up to five **distinct** eligible GUIDs per player. Copies and reward bonuses weight the sample. Ability eligibility checks for a free slot or an upgrade to an equipped ability. A successful pick excludes that GUID for the next two draft hands by default (`balance.exhaustedPicks`). The host decrements earlier reservations after each completed hand, including automatic passes. Rerolls exclude the current hand and leave exhaustion unchanged. The host also accounts for team-score payments, reservations, and free winner rerolls. [CardSystem](../Scripts/GameSettings/CardSystem.cs)

The HUD sends a proposed pick. The host accepts it only for the sender’s outstanding hand and current draft. Accepted picks wait until all choices are in. `AbilityCard.ApplyEffect` adds or upgrades a slot and `ItemCard.ApplyEffect` attaches an item. A failed effect consumes that pick, warns the owner, and allows the draw to finish. Disconnect cleanup removes the departing player’s outstanding pick or reward offer so the others can proceed. [AbilityCard](../Scripts/Cards/AbilityCard.cs) · [ItemCard](../Scripts/Cards/ItemCard.cs) · [RoundRewards](../Scripts/GameSettings/RoundRewards.cs) · [GameManager](../Scripts/Scenes/Game/GameManager.cs)

## Character composition and replication

`PlayerCharacter` inherits `CharacterbodyEntityComponent`. Each character stores its components in a dictionary keyed by concrete type. `AddComponent` sets the component’s parent and attaches node components as Godot children. Gameplay code looks up capabilities with `TryGetComponent<T>`. The character assembles health, damage intake, stats, abilities, buffs, inventory, movement, prediction, aim, and presentation. Attachment order matters where a component retrieves a sibling in `SetParent`, as movement prediction does with `MoveComponent`. [PlayerCharacter](../Scripts/PlayerScripts/PlayerCharacter.cs) · [CharacterbodyEntityComponent](../Scripts/Components/Core/CharacterbodyEntityComponent.cs)

| State or action | Owner and transport |
| --- | --- |
| Movement | NetworkManager negotiates the delivery profile. Owners predict quantized commands. The host resolves a buffered sequence per character and sends tick and ACK with movement state. Owners replay pending input, and observers interpolate position updates. [Settings and tests](../InputSyncKit/README.md) · [MovementPredictionComponent](../Scripts/Components/Movement/MovementPredictionComponent.cs) |
| Ability input and loadout | The owner sends reliable press/release requests. The host checks the sender against the character, then processes the slot state and casts. Loadout changes go to all peers, while runtime charge and cooldown updates go to the owner. [PlayerInput](../Scripts/PlayerScripts/PlayerInput.cs) · [AbilityComponent](../Scripts/Components/Combat/AbilityComponent.cs) |
| Spawned effects | The host’s `GlobalAbilitySpawner` uses a Godot `MultiplayerSpawner` to construct matching ability volumes, projectiles, minions, and visuals from spawn data. The match has a separate spawner for player characters. [GlobalAbilitySpawner](../Scripts/Abilities/Runtime/Spawning/GlobalAbilitySpawner.cs) · [Game scene](../Scenes/Game.tscn) |
| Health | The host resolves damage and healing. A `MultiplayerSynchronizer` publishes current and maximum health on change. Round resets also explicitly deliver the new health value to peers. [HealthComponent](../Scripts/Components/Combat/HealthComponent.cs) · [ReplicationHelper](../Scripts/ReplicationHelper.cs) |

## From a hit to a round result

A Fireball cast follows this path on the host. Other abilities can generate hits through different shapes or effects.

```mermaid
flowchart TD
    A[Fireball ability] -->|requests projectile| S[GlobalAbilitySpawner]
    S --> V[Projectile / AbilityVolume]
    V -->|hit| D[DamageAbleComponent]
    D -->|accepted| H[HitResolver]
    H -->|calculates damage| C[DamageCalculator]
    H -->|applies calculated damage| HP[HealthComponent]
    H -->|applies ailments| B[BuffManagerComponent]
    HP -->|player death| G[GameManager]
    G -->|requests round check| F[GameFlowController]
```

1. `DamageAbleComponent.ReceiveHit` checks target eligibility, runs interceptors, and gives an ally’s Aegis shared guard a chance to block. An accepted hit passes its context to `HitResolver`. [DamageAbleComponent](../Scripts/Components/Combat/DamageAbleComponent.cs)
2. `HitResolver` gathers hit modifiers from the source ability and the target’s buffs, then runs their before-hit hooks. `DamageCalculator` resolves damage types, conversion, bonuses, and mitigation. Health receives the damage and the resolver processes applicable ailments. After-hit hooks run if the target survives. Combo rules such as Shatter Strike’s Frost scaling also supply the HUD’s preview. [HitResolver](../Scripts/Abilities/Runtime/Combat/HitResolver.cs) · [DamageCalculator](../Scripts/Abilities/Damage/DamageCalculator.cs) · [CombatCombos](../Scripts/Abilities/Runtime/Combat/CombatCombos.cs)
3. On player death the host records the death, awards enemy kill credit in combat, cleans up the victim, and queues a deferred round check. A disconnect can trigger the same check. With one team alive, that team receives round points. With zero alive, there is no round winner. Every remaining team at or above the score target then appears in `Results`. [GameManager](../Scripts/Scenes/Game/GameManager.cs) · [LastTeamStandingMode](../Scripts/GameSettings/GameModes/LastTeamStanding.cs)
4. If play continues, the host respawns players, clears temporary buffs, restores health, and grants round rewards. Pending offers enter `Rewards` before `Draft`. Round one goes directly from `Loading` to `Draft`. After the configured draws, the host applies any arena rule, enables players, starts the shrinking area, and publishes `Combat`. The host applies outside-zone damage. [GameFlowController](../Scripts/GameSettings/GameFlowController.cs) · [RoundRewards](../Scripts/GameSettings/RoundRewards.cs) · [BattleRoyaleArea](../Scripts/Scenes/Game/BattleRoyaleArea.cs)

### Events and the HUD

`EventBus.Instance` carries process-local card, combat, and UI notifications. Each `GameManager` also owns a `MatchEventBus` for match and score changes. To follow a notification across the network, find the RPC or synchronizer that delivers its underlying state. For example, the phase RPC runs on every peer and emits local events. `RoundStart` signals entry into the draft, and `GamePhaseStarted` signals entry into combat. `Hud` subscribes to score changes and the local hand update to show the corresponding UI. [EventBus](../Scripts/EventBus/EventBus.cs) · [MatchEventBus](../Scripts/EventBus/MatchEventBus.cs) · [GameFlowController](../Scripts/GameSettings/GameFlowController.cs) · [Hud](../Scripts/Scenes/Game/Hud.cs)

## Working on a change

- **Tune a card** in the base configuration or use **Card Config** in the host lobby for a local override. For a new ability behavior, trace its GUID from configuration through the factory and concrete ability to its card. [Base configuration](../Config/card_base_config.json) · [Ability definitions](../Scripts/Abilities/Definitions) · [Ability reference](ability-reference.md)
- **Change a match rule** in the system that decides it. Adjust draw eligibility in `CardSystem`, survival criteria in the game mode, and the order of phases in `GameFlowController`. Keep player-visible defaults aligned with the lobby. [CardSystem](../Scripts/GameSettings/CardSystem.cs) · [Game modes](../Scripts/GameSettings/GameModes)
- **Verify multiplayer behavior** with two isolated peers. The playtest bridge can prepare decks, draft, send normal input, and compare the host’s and owner’s views. Use headless peers for match logic or rendered peers for HUD screenshots. The playtest guide lists Python tests for networking, ability upgrades, combos, the arena, and rewards. [Playtest setup and commands](../tools/playtest/README.md)

## Suggested improvements

- Define lobby and programmatic match defaults together so a test constructed from `GameModeSettings` starts with the same rules a host sees.
- Surface the outstanding startup step in the lobby or loading UI, including peers still confirming card configuration, loading the scene, or waiting for characters. This would make a stalled start easier to diagnose.
