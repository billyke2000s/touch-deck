using System;
using System.Collections.Generic;
using System.Linq;

namespace TouchDeck.Core
{
    /// <summary>Text format for cycle-key states in the editor:
    /// blocks separated by a line "---"; first line "Label | icon | colour", following lines = macro steps.</summary>
    public static class KeyStates
    {
        public static string ToText(IEnumerable<KeyState> states) => string.Join("\n---\n", states.Select(s =>
        {
            var head = string.Join(" | ", new[] { s.Label, s.Icon, s.Color }).TrimEnd(' ', '|');
            return s.Script.Length > 0 ? head + "\n" + s.Script : head;
        }));

        public static List<KeyState> Parse(string text)
        {
            var result = new List<KeyState>();
            var blocks = new List<List<string>> { new() };
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                if (raw.Trim() == "---") { blocks.Add(new()); continue; }
                blocks[^1].Add(raw);
            }
            foreach (var b in blocks)
            {
                var lines = b.SkipWhile(l => l.Trim().Length == 0).ToList();
                if (lines.Count == 0) continue;
                var head = lines[0].Split('|').Select(p => p.Trim()).ToArray();
                result.Add(new KeyState
                {
                    Label = head.ElementAtOrDefault(0) ?? "",
                    Icon = head.ElementAtOrDefault(1) ?? "",
                    Color = head.ElementAtOrDefault(2) ?? "",
                    Script = string.Join("\n", lines.Skip(1)).Trim(),
                });
            }
            return result;
        }
    }
}
