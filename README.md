# HexConquest

A hex grid territory strategy game with auto-battler combat built in Unity 6.

## Gameplay

- Procedurally generated hex map with land, ocean, and lakes (different seed every run)
- Claim territory groups of 4–9 hexes
- Harvest resources from individual hex tiles
- Move armies across the map and attack enemy/neutral territories
- Battles play out automatically in a separate arena — units fight until one side wins

## How to Run

### Requirements

- [Unity Hub](https://unity.com/download)
- Unity Editor **6000.0.72f1** (Unity 6)
  - In Unity Hub: *Installs → Add → search for `6000.0.72f1`*

### Steps

1. Clone the repo:
   ```
   git clone https://github.com/rafunful/hexconquest.git
   ```
2. Open Unity Hub → **Add project from disk** → select the cloned folder
3. Unity will auto-generate the `Library/` cache on first open (takes a few minutes)
4. Hit **Play**

No extra packages or setup needed — Unity resolves all dependencies from `Packages/manifest.json` automatically.
