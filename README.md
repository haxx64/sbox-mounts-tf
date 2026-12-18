# sbox-mounts-tf

A fork of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts) that extends the Team Fortress 2 mount for [s&box](https://sbox.game/): TF2 weapons, unlocks, player conditions and the Engineer's buildings as standalone Sandbox entities.

This is an unofficial community project, not affiliated with Valve or Facepunch. It contains no TF2 files: everything loads at runtime from your own installed copy of Team Fortress 2.

## Branches

The work is split into branches meant to go upstream as separate pull requests:

1. `mount/particle-random-path`: a particle converter fix.
2. `mount/source-viewmodel`: the viewmodel class rename and viewmodel fixes. Built on 1.
3. `tf2/core`: the shared TF2 rules: damage, crits, conditions, blasts, teams, HUD, shared guns and melee, and resupply cabinets. Built on 2.
4. One branch per class, each built on `tf2/core` only: `tf2/scout`, `tf2/soldier`, `tf2/pyro`, `tf2/demoman`, `tf2/heavy`, `tf2/engineer`, `tf2/medic` and `tf2/sniper`. Each has that class's weapons, unlocks and items.
5. `tf2/spy`: knife, revolvers, Disguise Kit, Invis Watch and Sapper. Built on `tf2/engineer`, since the Sapper needs buildings.

`main` follows upstream.

## License

MIT, the same as upstream. See the upstream repository for the mount system itself and its docs.
