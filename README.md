# sbox-mounts-tf

A fork of [Facepunch/sbox-mounts](https://github.com/Facepunch/sbox-mounts) that extends the Team Fortress 2 mount for [s&box](https://sbox.game/): TF2 weapons, unlocks, player conditions and the Engineer's buildings as standalone Sandbox entities.

This is an unofficial community project, not affiliated with Valve or Facepunch. It contains no TF2 files: everything loads at runtime from your own installed copy of Team Fortress 2.

## Branches

The work is rebuilt on Facepunch's current TF2 mount, as a chain of branches, each built on the one before:

1. `rework/base`: the fork's fixes, rebased onto upstream main.
2. `rework/tf2-schema`: weapon stats read from TF2's items_game and weapon scripts.
3. `rework/tf2-conditions`: one condition system for afterburn, Über, overheal, jars, bleeding, drinks and banners.
4. `rework/tf2-weapons`: RED and BLU entries for every weapon, item attributes, random crits and damage falloff, and wearables.
5. `rework/tf2-engineer`: building stats from objects.txt, metal, the Build and Destroy PDAs, the Mini-Sentry, and an inspector team switch.
6. `rework/tf2-spy`: cloak, disguise, the Disguise Kit and the Spy's watches.

`main` follows upstream.

## License

MIT, the same as upstream. See the upstream repository for the mount system itself and its docs.
