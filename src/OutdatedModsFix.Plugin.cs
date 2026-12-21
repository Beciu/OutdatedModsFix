// OutdatedModsFix runtime part: fixes for mods that still load after the update but misbehave.
//
// MoreUpgrades 1.7.3: the Map Cosmetics Tracker runs every frame and calls SetActive on map
// lights that were already destroyed, so it throws a NullReferenceException every frame
// (hundreds of thousands of log errors per session). Before it runs, drop the destroyed lights
// from its list.
//
// loaforcsSoundAPI_REPO 1.0.1: its prefix on Sound.PlayLoop reads Source.clip without checking
// Source. The game's own PlayLoop returns early for sounds with no clips, which can also have no
// Source (the Scout vehicle's damage smoke and fire loops). The prefix throws there, every frame,
// and the rest of ItemVehicle.Update never runs, so vehicles don't drive. Swap in the same prefix
// with that check.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

[BepInPlugin("beciu.outdatedmodsfix", "OutdatedModsFix", "1.2.0")]
[BepInDependency("bulletbot.moreupgrades", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency("me.loaforc.soundapi.repo", BepInDependency.DependencyFlags.SoftDependency)]
public class OutdatedModsFixPlugin : BaseUnityPlugin
{
    static FieldInfo trackerField, variablesField, ledField, sourceField, fetchedField;
    static PropertyInfo clipProperty;

    void Awake()
    {
        // Same settings file as the preloader part.
        var cfg = new ConfigFile(Path.Combine(Paths.ConfigPath, "OutdatedModsFix.cfg"), true);
        var harmony = new Harmony("beciu.outdatedmodsfix");
        if (cfg.Bind("Fixes", "SoundAPI.PlayLoop", true,
                "Stops loaforcsSoundAPI_REPO from breaking vehicles (and filling the log with errors). Set to false to never add this fix.").Value)
            FixSoundApi(harmony);
        if (!cfg.Bind("Fixes", "MoreUpgrades.MapCosmeticsTracker", true,
                "Stops MoreUpgrades' Map Cosmetics Tracker from filling the log with errors every frame. Set to false to never add this fix.").Value)
            return;

        Type display = AccessTools.TypeByName("MoreUpgrades.Plugin+<>c__DisplayClass17_0");
        if (display == null) return; // MoreUpgrades not installed
        MethodInfo update = AccessTools.Method(display, "<Awake>b__14");
        trackerField = AccessTools.Field(display, "mapCosmeticsTracker");
        variablesField = AccessTools.Field(AccessTools.TypeByName("MoreUpgrades.Classes.UpgradeItem"), "variables");
        ledField = AccessTools.Field(AccessTools.TypeByName("MoreUpgrades.Classes.CosmeticLEDInfo"), "ledObject");
        if (update == null || trackerField == null || variablesField == null || ledField == null)
        {
            Logger.LogWarning("This MoreUpgrades version is different, so its Map Cosmetics Tracker fix was skipped.");
            return;
        }
        harmony.Patch(update, new HarmonyMethod(typeof(OutdatedModsFixPlugin), "DropDestroyedLights"));
        Logger.LogInfo("Fixed MoreUpgrades' Map Cosmetics Tracker.");
    }

    void FixSoundApi(Harmony harmony)
    {
        Type patch = AccessTools.TypeByName("loaforcsSoundAPI.REPO.Patches.SoundPatch");
        if (patch == null) return; // SoundAPI for R.E.P.O. not installed
        MethodInfo theirs = AccessTools.Method(patch, "ResetAudioInfoFetched");
        Type sound = AccessTools.TypeByName("Sound");
        if (theirs == null || sound == null) return;
        sourceField = AccessTools.Field(sound, "Source");
        fetchedField = AccessTools.Field(sound, "AudioInfoFetched");
        clipProperty = sourceField == null ? null : AccessTools.Property(sourceField.FieldType, "clip");
        // PlayLoop has two versions: the game's, and the old one OutdatedModsFix adds back.
        var patched = new List<MethodBase>();
        foreach (MethodInfo m in AccessTools.GetDeclaredMethods(sound))
        {
            var info = m.Name == "PlayLoop" ? Harmony.GetPatchInfo(m) : null;
            if (info == null) continue;
            foreach (var p in info.Prefixes) if (p.PatchMethod == theirs) { patched.Add(m); break; }
        }
        if (patched.Count == 0 || sourceField == null || fetchedField == null || clipProperty == null)
        {
            Logger.LogWarning("loaforcsSoundAPI_REPO is different from 1.0.1, so its vehicle fix was skipped.");
            return;
        }
        foreach (MethodBase m in patched)
        {
            harmony.Unpatch(m, theirs);
            harmony.Patch(m, new HarmonyMethod(typeof(OutdatedModsFixPlugin), "ResetAudioInfoFetched"));
        }
        Logger.LogInfo("Fixed loaforcsSoundAPI_REPO breaking vehicles.");
    }

    // SoundAPI's prefix, with the missing check.
    static void ResetAudioInfoFetched(object __instance)
    {
        // Unity's == null is also true for destroyed objects.
        var source = sourceField.GetValue(__instance) as UnityEngine.Object;
        if (source == null) return;
        if (clipProperty.GetValue(source, null) as UnityEngine.Object == null) fetchedField.SetValue(__instance, false);
    }

    static void DropDestroyedLights(object __instance)
    {
        object tracker = trackerField.GetValue(__instance);
        var vars = tracker == null ? null : variablesField.GetValue(tracker) as Dictionary<string, object>;
        object value;
        if (vars == null || !vars.TryGetValue("Cosmetic LED Infos", out value)) return;
        IList list = value as IList;
        if (list == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            // Unity's == null is also true for destroyed objects.
            UnityEngine.Object led = list[i] == null ? null : ledField.GetValue(list[i]) as UnityEngine.Object;
            if (led == null) list.RemoveAt(i);
        }
    }
}
