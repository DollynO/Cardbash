# Playing Cardbash

Your deck determines what you can draw. Your draft choices determine what you can use in the arena. Win rounds by keeping at least one member of your team alive and eliminating the opposition. Win the match by reaching the team score target at round end.

## Set up a first duel

1. If you have no playable saved decks, the lobby provides a temporary **Starter deck**. To create your own, open **Deck Builder → New Deck** and include at least eight cards. Give the deck a name and click cards to add them. Include a manual attack such as Fireball so you can cast as soon as you draft it. Add a few different cards so you still have choices while a pick is exhausted. Click **Save**, then **Back**.
2. For LAN play, choose **Host Local Game**, select the LAN interface and share its address, the UDP port (default **7777**) and the copied local invite.
3. Friends choose **Join Local Game** and enter those details. For online play everyone chooses **Play Online** using the server address and their individual invitation.
4. In the lobby, choose a team and a deck. For a duel, choose **different team colors**. A deck marked **(missing cards)** references cards unavailable under this host’s configuration. Select another saved deck or have the host restore the missing definitions.
5. Everyone, including the host, marks themselves ready. The lobby owner clicks **Start**. If someone joins or the host edits card settings, check everyone’s ready status again.

## From the first hand to the result

```mermaid
flowchart TD
    A[Everyone ready] --> B[Draft from your own deck]
    B --> C[Fight in the arena]
    C --> D[Round ends and points are awarded]
    D --> E{Any team at the target?}
    E -->|Yes| F[Match results]
    E -->|No| G[Respawn and resolve round rewards]
    G --> B
```

### Choose your cards

The normal lobby gives you **three picks per round**. Each pick starts with a fresh hand of **up to five different cards**. Click a card, then **Submit**. Once everyone with a hand has submitted a choice, the picks take effect together. With no eligible cards, you wait for the others. After the final draw, combat begins.

| Choice | Effect |
| --- | --- |
| Draft an ability | A new ability fills an open slot, up to four. Draft the same ability again to upgrade it until it reaches its limit. When all slots are full, you can still draw eligible upgrades. |
| Draft an item | The item joins your build and applies its effect. Items leave your four ability slots free. |
| Add copies in Deck Builder | Up to four copies of a card increase its chance of appearing. A hand can show a given card once. The twelve indicators track different cards in the editor. You can save decks of other sizes. |
| Reserve a card | Use **Lock Card** on a card you want to keep and choose another card for this pick. Reserving costs **10 team points** and brings the reserved card into the next normal hand if it remains eligible. Unlocking it in the same hand refunds the cost. |
| Reroll | Trade the current hand for other eligible cards. A paid reroll costs **10 team points**. If there are no alternatives, you keep your hand and points. A successful reroll clears your reservation. |

By default a picked card skips the next two draws, even across rounds. If you take Fireball on draw one, it can return on draw four if it can still be upgraded. Rerolls keep the same exhaustion counters. Another copy raises the chance of drawing it when eligible. It shares the same exhaustion period.

### Fight and score

Move with **WASD**, aim with the **mouse**, and use **1–4** for the corresponding ability slots. Some abilities trigger passively and some respond to holding or releasing the key. The HUD shows charges and cooldowns. For a two-card combo, Ice Arrow can apply Frost, then Shatter Strike can spend those stacks for extra damage. [Abilities, upgrades, and ailments](ability-reference.md)

| Control | Action |
| --- | --- |
| C | Open or close your character statistics. Hover a HUD stat for its milestones. |
| Hold Shift over an ability | Inspect its base damage, modifiers and outgoing total. |
| Hold Tab | Show the player overview. |
| Tab / Shift+Tab while eliminated | Spectate the next / previous living player. |
| Esc | Open the game menu. |
| Alt+Enter | Toggle fullscreen. |

To remap **1–4**, open **Key Bindings** on the main menu, choose a slot and press the new key or mouse button.

The lobby owner sets the round rules. With the lobby defaults, an enemy kill earns **10 points**, the surviving team earns **15 points**, and the target is **100 points**. A round ends when at most one team has anyone alive. If everyone is eliminated, the round awards no survival points. The game then checks **every team’s score**, so reaching 100 on a kill still leaves the current fight to finish. Spending score on the draft can affect which team reaches the target.

During a long fight, the safe zone begins shrinking after **120 seconds** by default. The lobby starts with a shrink speed of **35** and **8 true damage per second** outside the boundary. Each second spent outside adds 5% of the starting rate. After 20 seconds outside, that is 16 damage per second. Safe time pauses the increase. The next round resets it. The final-zone preview is on by default. The owner can change these settings and enable friendly fire.

### Prepare for the next round

You respawn with health restored and temporary buffs cleared. Your drafted abilities, their upgrades, and items carry forward.

- **Round winners** each get one free reroll for the next draft phase. It expires when combat starts.
- **Other teams** can receive a catch-up offer. Choose a stat boon, commit to a five-card offer, or destroy one deck copy at nine or more cards. A card pick applies immediately. You may then add one copy for future drafts, even at 15 cards. Start with at least eight copies. Drawing a fully upgraded ability spends that slot and removes one copy at any deck size. The next draft waits for all offers to be resolved.
- With **Chaos draft** enabled, an eligible shared effect can apply to everyone, or an arena rule can change the coming fight. The owner controls this setting in the lobby.

After the final round, everyone returns to the lobby after five seconds. [Project home](../README.md)
