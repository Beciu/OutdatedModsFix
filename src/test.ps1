# Checks OutdatedModsFix against the installed game, without launching it.
# Run after every game update:  powershell -File test.ps1 -Core "<profile>\BepInEx\core"
param(
  [Parameter(Mandatory)] [string]$Core,
  [string]$Game = "C:\Program Files (x86)\Steam\steamapps\common\REPO\REPO_Data\Managed",
  [string]$Dll
)
$ErrorActionPreference = 'Stop'
if (-not $Dll) { $Dll = Join-Path $PSScriptRoot "..\package\patchers\OutdatedModsFix.dll" }
Add-Type -Path (Join-Path $Core "Mono.Cecil.dll")
try { Add-Type -Path (Join-Path $Core "BepInEx.dll") } catch { }   # some Unity types fail to load here; not needed
Add-Type -Path (Resolve-Path $Dll)

# Old signatures that outdated mods call: class, method, return type, parameter types
$expected = @(
  @('InputManager', 'KeyDown', 'System.Boolean', 'InputKey'),
  @('InputManager', 'KeyUp', 'System.Boolean', 'InputKey'),
  @('InputManager', 'KeyHold', 'System.Boolean', 'InputKey'),
  @('InputManager', 'InputDisplayReplaceTags', 'System.String', 'System.String,System.String,System.String'),
  @('PostProcessing', 'VignetteOverride', 'System.Void', 'UnityEngine.Color,System.Single,System.Single,System.Single,System.Single,System.Single,UnityEngine.GameObject'),
  @('PostProcessing', 'SaturationOverride', 'System.Void', 'System.Single,System.Single,System.Single,System.Single,UnityEngine.GameObject'),
  @('Sound', 'PlayLoop', 'System.Void', 'System.Boolean,System.Single,System.Single,System.Single'),
  @('PlayerController', 'OverrideSpeed', 'System.Void', 'System.Single,System.Single'),
  @('PlayerHealth', 'HurtOther', 'System.Void', 'System.Int32,UnityEngine.Vector3,System.Boolean,System.Int32'),
  @('PlayerTumble', 'TumbleSet', 'System.Void', 'System.Boolean,System.Boolean'),
  @('ChatManager', 'PossessChat', 'System.Void', 'ChatManager/PossessChatID,System.String,System.Single,UnityEngine.Color,System.Single,System.Boolean,System.Int32,UnityEngine.Events.UnityEvent'),
  @('PlayerVoiceChat', 'OverridePitch', 'System.Void', 'System.Single,System.Single,System.Single,System.Single,System.Boolean')
)

$res = New-Object Mono.Cecil.DefaultAssemblyResolver; $res.AddSearchDirectory($Game)
$rp = New-Object Mono.Cecil.ReaderParameters; $rp.AssemblyResolver = $res
$asm = [Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $Game "Assembly-CSharp.dll"), $rp)
$mod = $asm.MainModule
$before = @{}; foreach ($e in $expected) { $k = "$($e[0]).$($e[1])"; $before[$k] = @($mod.GetType($e[0]).Methods | Where-Object Name -eq $e[1]).Count }

[OutdatedModsFix]::Patch($asm)   # no BepInEx paths here, so it adds every fix

$fail = 0
foreach ($e in $expected) {
  $t = $mod.GetType($e[0]); $k = "$($e[0]).$($e[1])"
  $sig = "$($e[2]) $($e[0])::$($e[1])($($e[3]))"
  $found = $null
  for ($c = $t; $c -ne $null -and $c.Module -eq $mod; $c = $c.BaseType -as [Mono.Cecil.TypeDefinition]) {
    $found = $c.Methods | Where-Object { $_.Name -eq $e[1] -and $_.ReturnType.FullName -eq $e[2] -and (($_.Parameters | ForEach-Object { $_.ParameterType.FullName }) -join ',') -eq $e[3] } | Select-Object -First 1
    if ($found) { break }
  }
  $calls = if ($found) { @($found.Body.Instructions | Where-Object { $_.OpCode.Code -eq 'Call' } | ForEach-Object { $_.Operand.Name }) } else { @() }
  $now = @($t.Methods | Where-Object Name -eq $e[1]).Count
  if (-not $found) { "FAIL  missing: $sig"; $fail++ }
  elseif ($calls -notcontains $e[1]) { "FAIL  does not forward to the new $($e[1]): $sig"; $fail++ }
  elseif ($now -ne $before[$k]) { "FAIL  $k now has $now methods on the game class (was $($before[$k])): name lookups become ambiguous"; $fail++ }
  else { "ok    $k" }
}

# the patched file must still save and load
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("omf-test-" + [Guid]::NewGuid() + ".dll")
try { $asm.Write($tmp); [void][Mono.Cecil.ModuleDefinition]::ReadModule($tmp).Types.Count; "ok    patched file saves and loads" }
catch { "FAIL  patched file is broken: $($_.Exception.Message)"; $fail++ }
finally { $asm.Dispose(); Remove-Item $tmp -ErrorAction SilentlyContinue }

if ($fail) { "$fail check(s) failed."; exit 1 } else { "All checks passed." }
