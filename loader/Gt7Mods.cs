// SPDX-License-Identifier: GPL-2.0-only
// FEAT-GT7-917: isolated offline mod profiles. The manifest never supplies a command or a path.
using System;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RyGT
{
    static class Gt7Mods
    {
        const string Manifest = "profile.txt";
        internal static string Folder(string root)
        {
            return Path.Combine(root, "mods", GameInfo.GT7.TitleId);
        }

        static bool Physical(string path)
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }

        static bool Offline(string root)
        {
            string ini = GameInfo.GT7.IniPath(root);
            if (!File.Exists(ini) || !Physical(ini)) return false;
            var flags = File.ReadLines(ini).Where(line => string.Equals(line.Split('=')[0].Trim(),
                "online", StringComparison.OrdinalIgnoreCase)).ToArray();
            return flags.Length == 1 && flags[0].Trim() == "online=0";
        }

        static bool ValidId(string id)
        {
            return Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,47}\z");
        }

        static bool Available(string root)
        {
            string mods = Path.Combine(root, "mods");
            return Directory.Exists(mods) && Physical(mods) && Directory.Exists(Folder(root)) &&
                   Physical(Folder(root)) && Offline(root);
        }

        internal static string[] Discover(string root)
        {
            if (!Available(root)) return new string[0];
            return Directory.EnumerateDirectories(Folder(root))
                .Where(dir => ValidId(Path.GetFileName(dir)) && Physical(dir) && (File.Exists(Path.Combine(dir, Manifest)) || File.Exists(Path.Combine(dir, "mod.json"))))
                .Select(dir => Path.GetFileName(dir)).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        }

        internal static string Digest(string path)
        {
            using (var input = File.OpenRead(path))
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        internal static string Resolve(string root, string id)
        {
            if (id == null) return root;
            if (!ValidId(id) || !Available(root)) throw new InvalidDataException("Mods require offline GT7.");
            string dir = Path.Combine(Folder(root), id);
            string runtime = Path.Combine(dir, "runtime");
            string file = Path.Combine(dir, Manifest);
            string exe = Path.Combine(runtime, GameInfo.GT7.ExeName);
            if (!Directory.Exists(dir) || !Physical(dir) || !File.Exists(file) || !Physical(file) ||
                new FileInfo(file).Length > 256 || !Directory.Exists(runtime) || !Physical(runtime) ||
                !File.Exists(exe) || !Physical(exe) || !Offline(runtime))
                throw new InvalidDataException("Incomplete or online mod profile. Prepare it again in offline mode.");
            string[] lines = File.ReadAllLines(file);
            if (lines.Length != 3 || lines[0] != "RyGT-Profile-1" ||
                lines[1] != Digest(GameInfo.GT7.ExePath(root)) || lines[2] != Digest(exe))
                throw new InvalidDataException("GT7 or the mod changed. Rebuild the profile before playing.");
            return runtime;
        }

        internal sealed class Info
        {
            public int api { get; set; }
            public string name { get; set; }
            public string description { get; set; }
            public bool panel { get; set; }
        }

        internal static Info ReadInfo(string root, string id)
        {
            if (!Discover(root).Contains(id)) throw new InvalidDataException("Mod unavailable. Check offline mode.");
            var path = Path.Combine(Folder(root), id, "mod.json");
            if (!File.Exists(path)) return new Info { api = 1, name = id, description = "Offline profile" };
            if (!Physical(path) || new FileInfo(path).Length > 16384) throw new InvalidDataException("Invalid mod manifest.");
            var info = new JavaScriptSerializer().Deserialize<Info>(File.ReadAllText(path));
            if (info == null || info.api != 1 || string.IsNullOrWhiteSpace(info.name))
                throw new InvalidDataException("Expected a named mod with API version 1.");
            return info;
        }

        static string SelectionPath(string root)
        {
            return Path.Combine(root, GameInfo.GT7.TitleId + ".active-mod");
        }

        internal static string Selected(string root)
        {
            var path = SelectionPath(root);
            if (!File.Exists(path) || !Offline(root)) return null;
            if (!Physical(path) || new FileInfo(path).Length > 256)
                throw new InvalidDataException("Invalid mod selection. Disable mods in Settings.");
            var choice = File.ReadAllLines(path);
            if (choice.Length != 2 || !ValidId(choice[0]))
                throw new InvalidDataException("Invalid selection. Disable mods in Settings.");
            var id = choice[0];
            var marker = Path.Combine(Folder(root), id, Manifest);
            if (!Discover(root).Contains(id) || !File.Exists(marker) || !Physical(marker) ||
                new FileInfo(marker).Length > 256 || Digest(marker) != choice[1])
                throw new InvalidDataException("Profile changed or missing. Re-enable or disable it in Settings > Mods.");
            return id;
        }

        internal static void Select(string root, string id)
        {
            string path = SelectionPath(root);
            if (id == null) { File.Delete(path); return; }
            ReadInfo(root, id);
            var marker = Path.Combine(Folder(root), id, Manifest);
            if (!File.Exists(marker)) throw new InvalidDataException("Configure this mod and apply its changes first.");
            var digest = Digest(marker);
            Resolve(root, id);
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllLines(temp, new[] { id, digest });
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // Only called after explicit consent. A panel is trusted desktop code, never a sandbox.
        internal static Control CreatePanel(string root, string id)
        {
            if (!ReadInfo(root, id).panel) throw new InvalidDataException("No settings panel.");
            var dir = Path.Combine(Folder(root), id);
            var dll = Path.Combine(dir, id + ".Settings.dll");
            if (!File.Exists(dll) || !Physical(dll)) throw new InvalidDataException("Missing " + id + ".Settings.dll.");
            var type = Assembly.LoadFrom(dll).GetType("RyGTMod.Settings", true);
            var method = type.GetMethod("Create", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (method == null || !typeof(Control).IsAssignableFrom(method.ReturnType))
                throw new InvalidDataException("Expected RyGTMod.Settings.Create(string) returning a Control.");
            var panel = (Control)method.Invoke(null, new object[] { dir });
            if (panel == null || panel is Form) throw new InvalidDataException("Expected an embedded control.");
            return panel;
        }
    }

    partial class LoaderForm
    {
        void BuildModsPage()
        {
            var page = NewPage("Mods", "Mods", "Offline GT7 only. One active profile at a time, with separate settings and saves.");
            var box = new Panel { Dock = DockStyle.Top, Height = 535, Margin = new Padding(0) };
            page.Controls.Add(box);
            var list = new ComboBox { Left = 0, Top = 6, Width = 195, DropDownStyle = ComboBoxStyle.DropDownList };
            var refresh = new Button { Text = "Refresh", Left = 205, Width = 94, Height = 36 };
            var configure = new Button { Text = "Configure", Left = 306, Width = 108, Height = 36 };
            var enable = new Button { Text = "Enable", Left = 421, Width = 109, Height = 36 };
            var disable = new Button { Text = "Disable mods", Left = 537, Width = 135, Height = 36 };
            var status = new Label { Top = 44, Height = 28, AutoEllipsis = true };
            var description = new Label { Top = 73, Height = 40, AutoEllipsis = true };
            var host = new Panel { Top = 115, Height = 416, AutoScroll = true };
            box.Controls.AddRange(new Control[] { list, refresh, configure, enable, disable, status, description, host });
            box.Resize += delegate { status.Width = description.Width = host.Width = box.ClientSize.Width; };
            Action clear = delegate { while (host.Controls.Count > 0) host.Controls[0].Dispose(); };
            Action showActive = delegate
            {
                try { status.Text = "Play will start " + (Gt7Mods.Selected(root) ?? "regular GT7"); }
                catch (Exception e) { status.Text = e.Message; }
            };
            list.SelectedIndexChanged += delegate
            {
                clear();
                configure.Enabled = enable.Enabled = false;
                if (list.SelectedItem == null) return;
                try
                {
                    var mod = Gt7Mods.ReadInfo(root, (string)list.SelectedItem);
                    description.Text = mod.name + "   /   " + mod.description;
                    configure.Enabled = mod.panel;
                    enable.Enabled = true;
                }
                catch (Exception e) { description.Text = e.Message; }
            };
            Action reload = delegate
            {
                clear();
                list.Items.Clear();
                configure.Enabled = enable.Enabled = false;
                description.Text = "Select offline mode and install a mod in mods\\" + GameInfo.GT7.TitleId + ", then refresh.";
                try
                {
                    list.Items.AddRange(Gt7Mods.Discover(root));
                    if (list.Items.Count > 0) list.SelectedIndex = 0;
                    showActive();
                }
                catch (Exception e) { status.Text = e.Message; }
            };
            refresh.Click += delegate { reload(); };
            disable.Click += delegate
            {
                try { Gt7Mods.Select(root, null); clear(); showActive(); }
                catch (Exception e) { status.Text = e.Message; }
            };
            enable.Click += delegate
            {
                string id = (string)list.SelectedItem;
                if (MessageBox.Show(this, "Run " + id + "'s local executable and libraries on Play? Only enable trusted profiles. This replaces the active selection.",
                    "Enable offline mod", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try { Gt7Mods.Select(root, id); showActive(); }
                catch (Exception e) { status.Text = e.GetBaseException().Message; }
            };
            configure.Click += delegate
            {
                string id = (string)list.SelectedItem;
                if (MessageBox.Show(this, "Open " + id + "'s settings? Its settings DLL runs inside RyGT with your account's permissions. Only continue if you trust this mod.",
                    "Load mod panel", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                try
                {
                    clear();
                    var panel = Gt7Mods.CreatePanel(root, id);
                    panel.Dock = DockStyle.Fill;
                    host.Controls.Add(panel);
                    status.Text = "After applying changes, click Enable to confirm the new profile.";
                }
                catch (Exception e) { status.Text = e.GetBaseException().Message; }
            };
            reload();
        }
    }
}
