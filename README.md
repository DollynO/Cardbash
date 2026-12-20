# Cardbash

Cardbash is a multiplayer 2D arena game built with Godot and C#. Each player brings a deck. Before each fight, you draft abilities and items from that deck, then fight to be the last team standing. Your build carries into the next round. Kills and round wins earn team points, and the match ends when a team reaches the score target at round end.

## Play

For a first duel, one player hosts a local game and shares the address, port and invitation with the other player. You can use the starter deck or save your own in Deck Builder. Choose opposing teams and ready up. The player guide walks through the first draft, controls, rewards, and scoring. [Player guide](docs/player-guide.md) · [Ability reference](docs/ability-reference.md)

For LAN invitations, online play and Ubuntu service setup, see the [multiplayer guide](docs/multiplayer.md).

## Run from source

1. Install the **Godot 4.7 .NET editor** and a **.NET SDK capable of compiling .NET 8**. The project uses `Godot.NET.Sdk/4.7.0` and targets `net8.0`. [Project file](CardBase.csproj)
2. Import [project.godot](project.godot) in the editor and let the first asset import finish.
3. Build the C# project from the repository root with `dotnet build CardBase.csproj`. In Godot, press **F5** to run the game from its main menu.

## Release builds and server updates

On Linux, run `./cardbash build` for the Linux client and server, or
`./cardbash build all` to include Windows. Packages appear in `builds/`.
Run `./cardbash update user@host` to rebuild and restart an existing Ubuntu
installation. This disconnects players. See the [release guide](docs/multiplayer.md#build-and-update).

## Develop

Start with the architecture guide to trace a peer from the lobby to the arena, a card from the deck to an ability slot, or a hit through to the round result. For local multiplayer checks, the playtest guide gives commands for launching isolated peers and comparing their state. [Architecture guide](docs/architecture.md) · [Playtest guide](tools/playtest/README.md)

Use a Mermaid-capable Markdown viewer to see the diagrams. The surrounding text describes each flow.
