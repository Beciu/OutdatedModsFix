// OutdatedModsFix runtime part: fixes for mods that still load after the update but misbehave.
//
// MoreUpgrades 1.7.3: the Map Cosmetics Tracker runs every frame and calls SetActive on map
// lights that were already destroyed, so it throws a NullReferenceException every frame
// (hundreds of thousands of log errors per session). Before it runs, drop the destroyed lights
// from its list.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;

[BepInPlugin("beciu.outdatedmodsfix", "OutdatedModsFix", "1.1.0")]
[BepInDependency("bulletbot.moreupgrades", BepInDependency.DependencyFlags.SoftDependency)]
public class OutdatedModsFixPlugin : BaseUnityPlugin
{
    static FieldInfo trackerField, variablesField, ledField;

    void Awake()
    {
        // Same settings file as the preloader part.
        var cfg = new ConfigFile(Path.Combine(Paths.ConfigPath, "OutdatedModsFix.cfg"), true);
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
        new Harmony("beciu.outdatedmodsfix").Patch(update, new HarmonyMethod(typeof(OutdatedModsFixPlugin), "DropDestroyedLights"));
        Logger.LogInfo("Fixed MoreUpgrades' Map Cosmetics Tracker.");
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
