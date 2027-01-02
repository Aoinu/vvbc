using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using TMPro;
using TsukimiCode.UdonTools.Editor;
using UnityEngine;
using VRC.Udon;

namespace VVBC.Editor
{
    // The one text table of the menus, MenuTexts.tsv (docs/development/menu.md, "Languages"), and
    // what the menu builders do with it. A line is key, Japanese, English, Korean.
    // The repository tool menu_texts.py reads the same table and writes each view's text numbers.
    internal static class MenuTextTable
    {
        private const string TablePath = "Packages/org.vvbc.core/Editor/MenuTexts.tsv";
        private const string MenuFolder = "Packages/org.vvbc.core/Runtime/Gameplay/Menu/";
        private const string TextsClass = "MenuTextsBehaviour";
        private const char KeyMark = '@';
        // "@=key": a label its view writes. MenuTextsBehaviour must not write it too, or a change of language
        // could put the first text back over what the view shows.
        private const char ViewMark = '=';

        private sealed class Row { internal string Key, Prefix; internal string[] Texts; }

        internal static void CreatePrograms()
        {
            UmpireConsoleBuilder.EnsureProgram(TextsClass, MenuFolder);
            UmpireConsoleBuilder.EnsureProgram("MenuLanguageBehaviour", MenuFolder);
        }

        private static List<Row> Read()
        {
            var rows = new List<Row>();
            foreach (var line in File.ReadAllText(Path.GetFullPath(TablePath)).Split('\n').Select(l => l.TrimEnd('\r')))
            {
                if (line.Trim().Length == 0 || line[0] == '#') continue;
                var cells = line.Split('\t');
                if (cells.Length == 2 && cells[1].StartsWith("=")) { rows.Add(new Row { Key = cells[0], Prefix = cells[1].Substring(1) }); continue; }
                if (cells.Length != 4 || cells.Any(c => c.Length == 0)) throw new InvalidOperationException("MenuTexts.tsv: " + cells[0] + " needs a text in every language");
                // MenuTextsBehaviour's order: English, Japanese, Korean.
                rows.Add(new Row { Key = cells[0], Texts = new[] { cells[2], cells[1], cells[3] }.Select(t => t.Replace("\\n", "\n")).ToArray() });
            }
            var twice = rows.GroupBy(r => r.Key).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidOperationException("MenuTexts.tsv: " + twice.Key + " is there twice");
            return rows;
        }

        // The keys that start with `prefix`, in the table's order.
        internal static string[] KeysFrom(string prefix)
        {
            return Read().Where(r => r.Prefix == null && r.Key.StartsWith(prefix)).Select(r => r.Key).ToArray();
        }

        // The keys of the texts array of <view>Behaviour, in its order (menu_texts.py writes the same).
        private static string[] KeysOf(List<Row> rows, string view)
        {
            var keys = new List<string>();
            foreach (var row in rows.Where(r => Regex.IsMatch(r.Key, "^" + view + @"\.[A-Z]\w*$")))
                if (row.Prefix == null) keys.Add(row.Key);
                else keys.AddRange(rows.Where(r => r.Prefix == null && r.Key.StartsWith(row.Prefix)).Select(r => r.Key));
            return keys.ToArray();
        }

        // Writes the English text into every label under `root` that holds a key ("@key"), and adds
        // the object (under `logic`) that writes the other languages: these labels, and the texts of
        // every view under `root` that has some. A nested prefab with such an object looks after itself.
        internal static UdonBehaviour Apply(GameObject root, Transform logic)
        {
            var rows = Read();
            var texts = rows.Where(r => r.Prefix == null).ToDictionary(r => r.Key, r => r.Texts);
            var used = new List<string>();
            var missing = new List<string>();
            int Number(string key)
            {
                if (!texts.ContainsKey(key)) { missing.Add(key); return 0; }
                int at = used.IndexOf(key);
                if (at < 0) { at = used.Count; used.Add(key); }
                return at;
            }

            var labels = new List<TextMeshProUGUI>();
            var labelTexts = new List<int>();
            var written = new HashSet<TextMeshProUGUI>();
            foreach (var label in root.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (string.IsNullOrEmpty(label.text) || label.text[0] != KeyMark) continue;
                bool byView = label.text.Length > 1 && label.text[1] == ViewMark;
                string key = label.text.Substring(byView ? 2 : 1);
                if (!texts.TryGetValue(key, out var found)) { missing.Add(key); continue; }
                label.text = found[0];
                written.Add(label);
                if (byView) continue;
                int number = Number(key);
                labels.Add(label);
                labelTexts.Add(number);
            }

            var elsewhere = new HashSet<UdonBehaviour>();
            var all = root.GetComponentsInChildren<UdonBehaviour>(true);
            foreach (var other in all.Where(u => ClassOf(u) == TextsClass))
                if (other.publicVariables.TryGetVariableValue("views", out object listed) && listed is Array array)
                    foreach (var item in array) if (item is UdonBehaviour view) elsewhere.Add(view);
            var views = new List<UdonBehaviour>();
            var starts = new List<int> { 0 };
            var viewTexts = new List<int>();
            foreach (var view in all.Where(u => !elsewhere.Contains(u)))
            {
                string name = ClassOf(view);
                if (!name.EndsWith("Behaviour")) continue;
                var keys = KeysOf(rows, name.Substring(0, name.Length - "Behaviour".Length));
                if (keys.Length == 0) continue;
                viewTexts.AddRange(keys.Select(Number));
                views.Add(view);
                starts.Add(viewTexts.Count);
            }
            if (missing.Count > 0) throw new InvalidOperationException("MenuTexts.tsv has no " + string.Join(", ", missing.Distinct()));

            var go = new GameObject("Texts");
            go.transform.SetParent(logic, false);
            var udon = UnifiedMenuBuilder.AddUdon(go, TextsClass, MenuFolder);
            void Set(string symbol, object value) => UmpireConsoleBuilder.Set(udon, symbol, value);
            Set("english", used.Select(k => texts[k][0]).ToArray());
            Set("japanese", used.Select(k => texts[k][1]).ToArray());
            Set("korean", used.Select(k => texts[k][2]).ToArray());
            Set("labels", labels.ToArray());
            Set("labelTexts", labelTexts.ToArray());
            Set("views", views.ToArray());
            Set("viewStarts", starts.ToArray());
            Set("viewTexts", viewTexts.ToArray());

            // Words left in a label that is not a key: a text that no language changes.
            var words = root.GetComponentsInChildren<TextMeshProUGUI>(true).Where(l => !written.Contains(l) && Regex.IsMatch(l.text ?? "", "[A-Za-z]{4,}"))
                .Select(l => l.text).Distinct().ToArray();
            if (words.Length > 0) Debug.LogWarning("[VVBC] " + root.name + ": texts outside MenuTexts.tsv: " + string.Join(" | ", words));
            Debug.Log("[VVBC] " + root.name + ": " + labels.Count + " labels, " + views.Count + " views, " + used.Count + " texts in 3 languages");
            return udon;
        }

        private static string ClassOf(UdonBehaviour udon)
        {
            return udon.programSource is TsukimiProgramAsset asset && asset.sourceCsScript != null ? asset.sourceCsScript.name : "";
        }
    }
}
