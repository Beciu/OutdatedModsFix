// OutdatedModsFix - BepInEx 5 preloader patcher for R.E.P.O.
//
// Game updates sometimes add a new optional parameter to a game method. Mods built before
// the update still call the old version and crash with MissingMethodException.
// This patcher adds the old versions back while the game loads. Each one just calls the new
// method with the game's own default for the new parameter. Game files on disk are not changed.
//
// The old versions live in a small base class injected under the game class, so name-only
// lookups (Harmony [HarmonyPatch(typeof(X), "Name")]) still find exactly one method on X.
// Only fixes that an installed mod actually needs are added.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class OutdatedModsFix
{
    public static IEnumerable<string> TargetDLLs { get { return new[] { "Assembly-CSharp.dll" }; } }

    static readonly ManualLogSource Log = Logger.CreateLogSource("OutdatedModsFix");

    class Fix
    {
        public string Type, Method, Description; public int Keep; public bool OldHadExtraBool;
        public Fix(string type, string method, int keep, string desc, bool oldHadExtraBool = false)
        { Type = type; Method = method; Keep = keep; Description = desc; OldHadExtraBool = oldHadExtraBool; }
        public string Key { get { return Type + "." + Method; } }
    }

    // Keep = how many leading parameters of the NEW method the old version had.
    static readonly Fix[] Fixes =
    {
        new Fix("InputManager", "KeyDown", 1, "Old KeyDown(key). Used by SomeEmotesREPO, FreecamSpectate."),
        new Fix("InputManager", "KeyUp", 1, "Old KeyUp(key). Used by MoreUpgrades."),
        new Fix("InputManager", "KeyHold", 1, "Old KeyHold(key). Used by FreecamSpectate."),
        new Fix("PostProcessing", "VignetteOverride", 7, "Old VignetteOverride without priority. Used by LoveFixation."),
        new Fix("PostProcessing", "SaturationOverride", 5, "Old SaturationOverride without priority. Used by SteampunkItems."),
        new Fix("Sound", "PlayLoop", 4, "Old PlayLoop without volume. Used by Maxwell, FreddyEnemy, FNAF1Valuables."),
        new Fix("PlayerController", "OverrideSpeed", 2, "Old OverrideSpeed without sprint cap. Used by SteampunkItems, Retro Smashpack."),
        new Fix("PlayerHealth", "HurtOther", 4, "Old HurtOther. Used by FreddyEnemy."),
        new Fix("PlayerTumble", "TumbleSet", 2, "Old TumbleSet. Used by PocketCartPlus."),
        new Fix("ChatManager", "PossessChat", 8, "Old PossessChat without language. Used by PocketCartPlus, Retro Smashpack."),
        new Fix("PlayerVoiceChat", "OverridePitch", 4, "Old OverridePitch(4 numbers + on/off). Used by Retro Smashpack.", true),
    };
    const string ReplaceTagsKey = "InputManager.InputDisplayReplaceTags";

    static readonly Dictionary<string, TypeDefinition> Bases = new Dictionary<string, TypeDefinition>();

    public static void Patch(AssemblyDefinition asm)
    {
        var mod = asm.MainModule;
        ConfigFile cfg = null;
        ConfigEntry<bool> onlyNeeded = null;
        var allowed = new Dictionary<string, ConfigEntry<bool>>();
        try
        {
            cfg = new ConfigFile(Path.Combine(Paths.ConfigPath, "OutdatedModsFix.cfg"), true);
            onlyNeeded = cfg.Bind("General", "OnlyWhenNeeded", true,
                "Only add a fix when an installed mod uses the old method. Turn off to always add every enabled fix.");
            foreach (var f in Fixes)
                allowed[f.Key] = cfg.Bind("Fixes", f.Key, true, f.Description + " Set to false to never add this fix.");
            allowed[ReplaceTagsKey] = cfg.Bind("Fixes", ReplaceTagsKey, true,
                "Old InputDisplayReplaceTags that returned text. Used by SteampunkItems. Set to false to never add this fix.");
        }
        catch (Exception e) { Log.LogWarning("Could not read the settings file, using the defaults: " + e.Message); }

        Dictionary<string, List<string>> users = null;
        if (onlyNeeded == null || onlyNeeded.Value)
        {
            try { users = ScanPlugins(); }
            catch (Exception e) { Log.LogWarning("Could not check your installed mods, so every enabled fix will be added: " + e.Message); }
        }

        int added = 0;
        foreach (var f in Fixes)
        {
            if (!Wanted(f.Key, allowed, users)) continue;
            try { if (AddForwarder(mod, f)) { added++; Report(f.Key, users); } }
            catch (Exception e) { Log.LogWarning("Could not add " + f.Key + ": " + e.Message); }
        }
        if (Wanted(ReplaceTagsKey, allowed, users))
        {
            try { if (AddInputDisplayReplaceTags(mod)) { added++; Report(ReplaceTagsKey, users); } }
            catch (Exception e) { Log.LogWarning("Could not add " + ReplaceTagsKey + ": " + e.Message); }
        }
        Log.LogInfo(added == 0 ? "No installed mod needs a fix." : "Added " + added + " fix(es) for outdated mods.");
    }

    static bool Wanted(string key, Dictionary<string, ConfigEntry<bool>> allowed, Dictionary<string, List<string>> users)
    {
        ConfigEntry<bool> e;
        if (allowed.TryGetValue(key, out e) && !e.Value) { Log.LogInfo("Turned off in config: " + key); return false; }
        return users == null || users.ContainsKey(key);
    }

    static void Report(string key, Dictionary<string, List<string>> users)
    {
        List<string> u;
        Log.LogInfo("Fixed " + key + (users != null && users.TryGetValue(key, out u) ? " for: " + string.Join(", ", u.ToArray()) : ""));
    }

    // Which installed plugins call an old method? key -> plugin folder names
    static Dictionary<string, List<string>> ScanPlugins()
    {
        var result = new Dictionary<string, List<string>>();
        var byName = new Dictionary<string, List<Fix>>();
        foreach (var f in Fixes)
        {
            List<Fix> l; if (!byName.TryGetValue(f.Method, out l)) byName[f.Method] = l = new List<Fix>(); l.Add(f);
        }
        var rp = new ReaderParameters { ReadingMode = ReadingMode.Deferred };
        // "*" + manual extension check: works the same on case-sensitive file systems (Linux) and Windows
        foreach (var dll in Directory.GetFiles(Paths.PluginPath, "*", SearchOption.AllDirectories))
        {
            if (!dll.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            var file = Path.GetFileName(dll);
            if (file.StartsWith("MMHOOK", StringComparison.OrdinalIgnoreCase)) continue;
            string owner = OwnerName(dll);
            try
            {
                using (var m = ModuleDefinition.ReadModule(dll, rp))
                {
                    if (!m.AssemblyReferences.Any(r => r.Name == "Assembly-CSharp")) continue;
                    foreach (var mr in m.GetMemberReferences().OfType<MethodReference>())
                    {
                        var dt = mr.DeclaringType; if (dt == null) continue;
                        string key = null;
                        List<Fix> cands;
                        if (byName.TryGetValue(mr.Name, out cands))
                            foreach (var f in cands)
                                if (dt.Name == f.Type && dt.Scope != null && dt.Scope.Name == "Assembly-CSharp" &&
                                    mr.Parameters.Count == f.Keep + (f.OldHadExtraBool ? 1 : 0)) { key = f.Key; break; }
                        if (key == null && dt.Name == "InputManager" && dt.Scope != null && dt.Scope.Name == "Assembly-CSharp" && mr.Name == "InputDisplayReplaceTags" && mr.ReturnType.FullName == "System.String")
                            key = ReplaceTagsKey;
                        if (key == null) continue;
                        List<string> l; if (!result.TryGetValue(key, out l)) result[key] = l = new List<string>();
                        if (!l.Contains(owner)) l.Add(owner);
                    }
                }
            }
            catch { /* not a .NET assembly or unreadable: ignore */ }
        }
        return result;
    }

    static string OwnerName(string dll)
    {
        var rel = dll.Substring(Paths.PluginPath.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '\\', '/');
        var first = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar, '\\', '/')[0];
        return first.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? Path.GetFileNameWithoutExtension(first) : first;
    }

    // Insert  X : X__OutdatedModsFix : OriginalBase  (once per game class)
    static TypeDefinition GetShimBase(ModuleDefinition mod, TypeDefinition type)
    {
        TypeDefinition sb;
        if (Bases.TryGetValue(type.FullName, out sb)) return sb;
        var oldBase = type.BaseType;
        sb = new TypeDefinition(type.Namespace, type.Name + "__OutdatedModsFix",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Class | TypeAttributes.BeforeFieldInit, oldBase);
        var oldCtor = new MethodReference(".ctor", mod.TypeSystem.Void, oldBase) { HasThis = true };
        var ctor = new MethodDefinition(".ctor", MethodAttributes.Family | MethodAttributes.HideBySig |
            MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, mod.TypeSystem.Void);
        var il = ctor.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Call, mod.ImportReference(oldCtor)); il.Emit(OpCodes.Ret);
        sb.Methods.Add(ctor);
        mod.Types.Add(sb);
        type.BaseType = sb;
        foreach (var c in type.Methods.Where(m => m.IsConstructor && !m.IsStatic && m.HasBody))
            foreach (var ins in c.Body.Instructions)
            {
                var mr = ins.Operand as MethodReference;
                if (ins.OpCode == OpCodes.Call && mr != null && mr.Name == ".ctor" && mr.DeclaringType.FullName == oldBase.FullName)
                    ins.Operand = ctor;
            }
        Bases[type.FullName] = sb;
        return sb;
    }

    static bool AddForwarder(ModuleDefinition mod, Fix f)
    {
        var type = mod.GetType(f.Type);
        if (type == null) { Log.LogWarning("Game class not found: " + f.Type); return false; }
        var target = type.Methods.Where(m => m.Name == f.Method && m.Parameters.Count > f.Keep && !m.IsStatic)
                                 .OrderByDescending(m => m.Parameters.Count).FirstOrDefault();
        if (target == null) { Log.LogWarning("Game method not found: " + f.Key); return false; }

        var oldTypes = target.Parameters.Take(f.Keep).Select(p => p.ParameterType.FullName).ToList();
        if (f.OldHadExtraBool) oldTypes.Add("System.Boolean");
        if (type.Methods.Any(m => m.Name == f.Method && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(oldTypes)))
            return false; // the game still has the old version

        var sb = GetShimBase(mod, type);
        var shim = new MethodDefinition(f.Method, MethodAttributes.Public | MethodAttributes.HideBySig, target.ReturnType);
        for (int i = 0; i < f.Keep; i++)
            shim.Parameters.Add(new ParameterDefinition(target.Parameters[i].Name, ParameterAttributes.None, target.Parameters[i].ParameterType));
        if (f.OldHadExtraBool)
            shim.Parameters.Add(new ParameterDefinition("_unused", ParameterAttributes.None, mod.TypeSystem.Boolean));

        var il = shim.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, type);
        for (int i = 0; i < f.Keep; i++) il.Emit(OpCodes.Ldarg, shim.Parameters[i]);
        for (int i = f.Keep; i < target.Parameters.Count; i++) EmitDefault(il, target.Parameters[i]);
        il.Emit(OpCodes.Call, target);
        il.Emit(OpCodes.Ret);
        sb.Methods.Add(shim);
        return true;
    }

    static void EmitDefault(ILProcessor il, ParameterDefinition p)
    {
        string t = p.ParameterType.FullName;
        object c = p.HasConstant ? p.Constant : null;
        switch (t)
        {
            case "System.Boolean": il.Emit(OpCodes.Ldc_I4, (c != null && (bool)c) ? 1 : 0); return;
            case "System.Int32": il.Emit(OpCodes.Ldc_I4, c != null ? Convert.ToInt32(c) : 0); return;
            case "System.Single": il.Emit(OpCodes.Ldc_R4, c != null ? Convert.ToSingle(c) : 0f); return;
            case "System.String":
                if (c == null) il.Emit(OpCodes.Ldnull); else il.Emit(OpCodes.Ldstr, (string)c); return;
        }
        if (!p.ParameterType.IsValueType) { il.Emit(OpCodes.Ldnull); return; }
        throw new NotSupportedException("no default for parameter " + p.Name + " of type " + t);
    }

    // Old: string InputManager.InputDisplayReplaceTags(string, string, string)
    // New: void version that calls SemiFunc.InputDisplayReplaceTags and throws the result away.
    static bool AddInputDisplayReplaceTags(ModuleDefinition mod)
    {
        var type = mod.GetType("InputManager");
        var semi = mod.GetType("SemiFunc");
        if (type == null || semi == null) return false;
        if (type.Methods.Any(m => m.Name == "InputDisplayReplaceTags" && m.ReturnType.FullName == "System.String")) return false;
        var src = semi.Methods.FirstOrDefault(m => m.Name == "InputDisplayReplaceTags" && m.IsStatic &&
                                                   m.ReturnType.FullName == "System.String" && m.Parameters.Count == 3);
        if (src == null) return false;
        var sb = GetShimBase(mod, type);
        var shim = new MethodDefinition("InputDisplayReplaceTags", MethodAttributes.Public | MethodAttributes.HideBySig, src.ReturnType);
        foreach (var p in src.Parameters) shim.Parameters.Add(new ParameterDefinition(p.Name, ParameterAttributes.None, p.ParameterType));
        var il = shim.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2); il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Call, src);
        il.Emit(OpCodes.Ret);
        sb.Methods.Add(shim);
        return true;
    }
}
