# sbox-mounts-tf

A fork of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts) that extends the Team Fortress 2 mount for [s&box](https://sbox.game/): TF2 weapons, unlocks, player conditions and the Engineer's buildings as standalone Sandbox entities.

This is an unofficial community project, not affiliated with Valve or Facepunch. It contains no TF2 files: everything loads at runtime from your own installed copy of Team Fortress 2.

## Branches

The work is split into stacked branches, each built on the one before, meant to go upstream as separate pull requests:

1. `mount/particle-random-path`: a particle converter fix.
2. `mount/source-viewmodel`: the viewmodel class rename and reload changes.
3. `tf2/weapons`: every class's stock weapons and unlocks, damage, crits and conditions.
4. `tf2/engineer`: sentry, dispenser, teleporter, PDAs, Wrench, metal and resupply cabinets.
5. `tf2/spy`: Invis Watch, Disguise Kit and Sapper.

`main` follows upstream.

## License

MIT, the same as upstream. See the upstream repository for the mount system itself and its docs.
