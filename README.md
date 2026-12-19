# sbox-mounts-tf

A fork of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts) that extends the Team Fortress 2 mount for [s&box](https://sbox.game/): TF2 weapons, unlocks, player conditions and the Engineer's buildings as standalone Sandbox entities.

This is an unofficial community project, not affiliated with Valve or Facepunch. It contains no TF2 files: everything loads at runtime from your own installed copy of Team Fortress 2.

## Branches

The work is split into ten pull requests for upstream. Each `pr/` branch is one commit on top of the one before, and the first is on upstream `main`:

1. `pr/1-particles`: a particle converter fix used by the healing beams.
2. `pr/2-item-schema`: weapon stats read from TF2's items_game attributes.
3. The condition system, in four parts:
   - `pr/3a-teams`: team and rules hooks a game mode can replace, and TF2 class bodies.
   - `pr/3b-damage`: TF2's damage rules: ramp-up, falloff, crits and random crit rolls.
   - `pr/3c-conditions`: one condition system for afterburn, Über, overheal, jars, bleeding, drinks and banners.
   - `pr/3d-condition-weapons`: existing weapons moved onto the condition system, and one shared blast.
4. `pr/4-weapons`: RED and BLU entries for every weapon, hit effects from attributes, random crits and damage falloff.
5. `pr/5-items`: carried-item attributes, blast falloff and wearables.
6. `pr/6-engineer`: building data from objects.txt, metal, the Build and Destroy PDAs, the Mini-Sentry and an inspector team switch.
7. `pr/7-spy`: cloak, disguise, the Disguise Kit and the Spy's watches.

The `rework/` branches hold the same work with its full commit history.

`main` follows upstream.

## License

MIT, the same as upstream. See the upstream repository for the mount system itself and its docs.
