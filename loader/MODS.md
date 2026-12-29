# Offline mod API v1 · FEAT-GT7-917

The GT7 launcher looks under `mods/CUSA24769/<id>` when offline. Use an ASCII
letter or digit first, then ASCII letters, digits, underscores or hyphens. The
maximum length is 48. The example below uses the folder `MyMod`.

## Discovery

Add a UTF-8 `mod.json`. Refresh reads metadata only. Keep it under 16 KiB.

```json
{
  "api": 1,
  "name": "My Mod",
  "description": "Explain what to configure and apply.",
  "panel": true
}
```

Set `panel` to false for a mod prepared by an external tool. A profile with just
`profile.txt` still works. With a panel, the mod is discoverable before setup.

## Custom controls

Build a .NET Framework WinForms library named `MyMod.Settings.dll` beside
`mod.json`. Each assembly must have a unique identity. The loader calls this
public entry point on the UI thread after the user accepts the trust warning.

```csharp
using System.IO;
using System.Windows.Forms;

namespace RyGTMod {
    public static class Settings {
        public static Control Create(string directory) {
            var path = Path.Combine(directory, "demo.enabled");
            var box = new CheckBox { Text = "Show timer", Checked = File.Exists(path) };
            box.CheckedChanged += delegate {
                if (box.Checked) File.WriteAllText(path, "1");
                else File.Delete(path);
            };
            return box;
        }
    }
}
```

This example demonstrates persistence only. The mod is responsible for using
its settings and preparing a playable profile. Build with
`csc /target:library /out:MyMod.Settings.dll /r:System.Windows.Forms.dll Settings.cs`.
No RyGT build reference is needed. Target C# 5 for compatibility. Return a
Control or UserControl. The host docks it into a region about 680 × 415 pixels
or larger. Provide scrolling as needed. Avoid blocking the UI. Stop timers on
disposal. Save edits before switching panels. Restart RyGT after changing DLLs.

## Enabling and launching

Follow the [profile layout](UNIFIED-LAUNCHER.md#offline-gt7-mod-profiles-feat-gt7-917).
The mod builds its own offline `runtime` and writes the marker last. The launcher
does not invoke commands from metadata. Enable validates the original and profile
executables and records the folder ID and marker digest in `CUSA24769.active-mod`
at the launcher root. Play revalidates after normal setup. Enable again after a
rebuild. Disable removes the selection without deleting files or progress.
Online mode never selects a mod. Complete profiles are mutually exclusive.

## Trust and limitations

A DLL is trusted desktop code. It can access files, crash the launcher or start
processes. Disabling a profile cannot unload .NET code already loaded by a user.
Restart the launcher to unload it. Checksums detect stale copies, not malicious
mods. Never share a generated runtime or used mod folder. No update service,
dependency resolver, runtime composition or automatic migration is provided.

See [GT7Music](https://github.com/ChristopherLittle51/GT7Music) for a working
example. This prototype was developed with AI assistance.
