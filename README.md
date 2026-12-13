<img src="package/icon.png" width="96" align="right">

# OutdatedModsFix

A BepInEx preloader patcher for R.E.P.O. that keeps older mods working after the November 2026 game update.
Get it from Thunderstore. This repo has the source.

## Why mods broke

The update gave several game functions one extra parameter with a default value. For example:

```csharp
// before
void PlayLoop(bool playing, float fadeIn, float fadeOut, float pitch)
// after
void PlayLoop(bool playing, float fadeIn, float fadeOut, float pitch, float volumeMultiplier = 1)
```

Default values only exist for the C# compiler. A mod compiled against the old game has the old
signature baked into it, and .NET looks for that exact signature when the mod runs. It no longer
exists, so the call throws:

```
MissingMethodException: Method not found: void .Sound.PlayLoop(bool,single,single,single)
```

Some mods hit this once at startup, and others hit it every frame. LoveFixation alone logged over 80,000 errors in one session.

## What the patcher does

BepInEx runs preloader patchers before the game's code is loaded, and lets them edit `Assembly-CSharp.dll`
in memory. Nothing on disk changes.

For each affected game class, OutdatedModsFix adds the old signature back. The added method calls the new one,
passing the game's own default value for the new parameter, so an old mod gets the same result as the game would give it:

```csharp
// added at load time
public void PlayLoop(bool playing, float fadeIn, float fadeOut, float pitch)
    => ((Sound)this).PlayLoop(playing, fadeIn, fadeOut, pitch, 1f);
```

The defaults are read from the game file itself, not typed into this mod. If a later update changes a default,
the fix uses the new value.

### Why the old methods live in a base class

The first version added the old method right next to the new one, as a normal overload. That fixed the crashes
but broke other mods. Many mods find game methods by name only, for example Harmony's
`[HarmonyPatch(typeof(Sound), "PlayLoop")]`. With two methods of that name, the lookup fails with
`AmbiguousMatchException`. That broke SoundAPI, and with it about 25 sound mods.

So the patcher inserts a small empty class between the game class and its parent:

```
Sound : Sound__OutdatedModsFix : object
        └─ old PlayLoop(bool, float, float, float) lives here
```

- Old mods call `Sound::PlayLoop(old signature)`. .NET doesn't find it on `Sound`, checks the parent class, and finds it there.
- Name lookups such as Harmony's only look at methods declared on `Sound` itself, so they still find exactly one `PlayLoop`.

The game class's constructors are updated to call the new parent's constructor, which then calls the original parent.
The inserted class has no fields, so Unity's saved data for these objects is unchanged.

### Only what's needed

At startup the patcher reads every DLL in `BepInEx/plugins` with Mono.Cecil and lists which old signatures they reference.
It only adds those, and logs which mod needed each one:

```
[OutdatedModsFix] Fixed Sound.PlayLoop for: EverSkiesVR-Maxwell, OrtonLongGaming-FreddyEnemy, Unbe-FNAF1Valuables
[OutdatedModsFix] Added 12 fix(es) for outdated mods.
```

The scan took about 165 ms for a pack with 100+ mods. It skips the `MMHOOK_*` files, and it only counts references
to classes from the game itself, so a mod's own class named `Sound` doesn't count.

## What it fixes

| Game function | Old signature | New parameter filled with |
|---|---|---|
| `InputManager.KeyDown / KeyUp / KeyHold` | `(InputKey)` | `allowWhenDisabled = false` |
| `InputManager.InputDisplayReplaceTags` | returned `string` | now `void`; the old one returns `SemiFunc.InputDisplayReplaceTags(...)` |
| `PostProcessing.VignetteOverride` | 7 parameters | `_priority = 999` |
| `PostProcessing.SaturationOverride` | 5 parameters | `_priority = 999` |
| `Sound.PlayLoop` | 4 parameters | `volumeMultiplier = 1` |
| `PlayerController.OverrideSpeed` | `(float, float)` | `_sprintCap = -1` |
| `PlayerHealth.HurtOther` | 4 parameters | `hurtByHeal = false` |
| `PlayerTumble.TumbleSet` | `(bool, bool)` | `_reset = false` |
| `ChatManager.PossessChat` | 8 parameters | `_localeCode = null` |
| `PlayerVoiceChat.OverridePitch` | `(float x4, bool)` | the bool is ignored, oscillation `= 0` |

`OverridePitch` is the only inexact one. The old version had an on/off value that the new one doesn't have,
so the first four numbers are passed on and the on/off value is dropped.

Tested with SomeEmotesREPO, FreecamSpectate, MoreUpgrades, LoveFixation, SteampunkItems, Maxwell,
FreddyEnemy, FNAF1Valuables, PocketCartPlusFixed and Jake and Liv's Retro Smashpack.

## Limits

- It can't fix mods that use something the game removed entirely (for example LateRepo uses `SteamManager.instance`,
  which is gone), or that changed meaning.
- It can't fix breaks caused by other mods' updates, such as REPOLib's API changes. Preloader patchers can only edit game assemblies.
- LateJoinPlus searches for `PlayerTumble.TumbleSet` in a way that also sees parent classes. When that fix is active, it turns off its
  "admin can't tumble" option. The fix is only added if a mod such as PocketCartPlus needs it.

## Settings

`BepInEx/config/OutdatedModsFix.cfg`:

- `General.OnlyWhenNeeded` (default `true`): only add fixes that installed mods use.
- `Fixes.<Class>.<Method>` (default `true`): set to `false` to never add that fix.

## Windows and Linux

R.E.P.O. has no native Linux build, so Linux players run the Windows build through Proton, with the same BepInEx.
The patcher uses only .NET and BepInEx APIs and handles both path separators. The release zip uses forward slashes.
It has been tested on Windows only.

## Building

You need Windows with .NET Framework 4 (`csc.exe` ships with Windows) and a BepInEx `core` folder for `Mono.Cecil.dll` and `BepInEx.dll`.
Any r2modman R.E.P.O. profile has one.

```powershell
.\build.ps1 -Core "$env:APPDATA\r2modmanPlus-local\REPO\profiles\<profile>\BepInEx\core"
```

This writes `package/patchers/OutdatedModsFix.dll` and `OutdatedModsFix-<version>.zip`, ready for Thunderstore.

## Testing

After a game update, check whether every fix still applies, without launching the game:

```powershell
.\src\test.ps1 -Core "<profile>\BepInEx\core" -Game "<Steam>\steamapps\common\REPO\REPO_Data\Managed"
```

It patches a copy of `Assembly-CSharp.dll` in memory and checks three things:
- each old signature exists and calls the new method;
- the game classes still have exactly one method with each name;
- the patched file can be saved and loaded again.

## Files

| Path | What it is |
|---|---|
| `src/OutdatedModsFix.cs` | The patcher |
| `src/test.ps1` | The test above |
| `src/make_icon.ps1` | Draws `package/icon.png` |
| `build.ps1` | Builds the DLL and the zip |
| `package/` | Thunderstore files: manifest, store README, changelog, icon |

## License

MIT
