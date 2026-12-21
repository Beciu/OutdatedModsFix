# OutdatedModsFix

Fixes older mods that crash after the November 2026 R.E.P.O. update with `MissingMethodException`,
stops MoreUpgrades' Map Cosmetics Tracker from filling the log with errors every frame,
and fixes vehicles not driving when loaforcsSoundAPI_REPO is installed.

It adds back the old game functions these mods still call, only for the mods you have installed.
Game files aren't changed.

## Mods it fixes

SomeEmotesREPO, FreecamSpectate, MoreUpgrades, LoveFixation, SteampunkItems, Maxwell, FreddyEnemy,
FNAF1Valuables, PocketCartPlus, loaforcsSoundAPI_REPO, Jake and Liv's Retro Smashpack, and any other mod that calls the same old functions.

## Good to know

- Every player in the lobby should install it.
- Works on Windows and on Linux (Proton).
- Can't fix mods that use something the game removed completely, such as LateRepo.
- If PocketCartPlus is installed, LateJoinPlus turns off its "admin can't tumble" option.
- Each fix can be turned off in `BepInEx/config/OutdatedModsFix.cfg`.
