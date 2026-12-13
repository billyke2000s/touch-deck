using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using static TouchDeck.Core.Native;

namespace TouchDeck.Core
{
    /// <summary>A parsed key combination such as Ctrl+Shift+F13.</summary>
    public sealed class Hotkey
    {
        public bool Ctrl, Shift, Alt, Win;
        public Key Key = Key.None;

        static readonly Dictionary<string, Key> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Esc"] = Key.Escape, ["Escape"] = Key.Escape, ["Enter"] = Key.Return, ["Return"] = Key.Return,
            ["Del"] = Key.Delete, ["Ins"] = Key.Insert, ["PgUp"] = Key.PageUp, ["PgDn"] = Key.PageDown,
            ["PageDown"] = Key.PageDown, ["PageUp"] = Key.PageUp, ["Space"] = Key.Space, ["Tab"] = Key.Tab,
            ["Backspace"] = Key.Back, ["Back"] = Key.Back, ["PrintScreen"] = Key.PrintScreen, ["PrtSc"] = Key.PrintScreen,
            ["Up"] = Key.Up, ["Down"] = Key.Down, ["Left"] = Key.Left, ["Right"] = Key.Right,
            ["`"] = Key.Oem3, ["-"] = Key.OemMinus, ["="] = Key.OemPlus, ["["] = Key.OemOpenBrackets, ["]"] = Key.OemCloseBrackets,
            [";"] = Key.OemSemicolon, ["'"] = Key.OemQuotes, [","] = Key.OemComma, ["."] = Key.OemPeriod, ["/"] = Key.OemQuestion,
            ["\\"] = Key.OemBackslash, ["#"] = Key.OemQuotes,
        };

        public static bool TryParse(string? text, out Hotkey hotkey)
        {
            hotkey = new Hotkey();
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries))
            {
                var part = raw;
                if (part.Length == 0) continue;
                switch (part.ToLowerInvariant())
                {
                    case "ctrl": case "control": hotkey.Ctrl = true; continue;
                    case "shift": hotkey.Shift = true; continue;
                    case "alt": hotkey.Alt = true; continue;
                    case "win": case "windows": case "meta": hotkey.Win = true; continue;
                }
                if (hotkey.Key != Key.None) return false; // only one main key
                if (Aliases.TryGetValue(part, out var alias)) hotkey.Key = alias;
                else if (part.Length == 1 && char.IsDigit(part[0])) hotkey.Key = Key.D0 + (part[0] - '0');
                else if (Enum.TryParse(part, true, out Key k) && k != Key.None) hotkey.Key = k;
                else return false;
            }
            return hotkey.Key != Key.None || hotkey.Ctrl || hotkey.Shift || hotkey.Alt || hotkey.Win;
        }

        public static string Format(bool ctrl, bool shift, bool alt, bool win, Key key)
        {
            var parts = new List<string>();
            if (ctrl) parts.Add("Ctrl");
            if (shift) parts.Add("Shift");
            if (alt) parts.Add("Alt");
            if (win) parts.Add("Win");
            if (key != Key.None)
            {
                parts.Add(key switch
                {
                    >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
                    Key.Return => "Enter",
                    Key.Back => "Backspace",
                    _ => key.ToString(),
                });
            }
            return string.Join("+", parts);
        }

        public override string ToString() => Format(Ctrl, Shift, Alt, Win, Key);
    }

    /// <summary>Sends keyboard input with SendInput. Input goes to whatever window has focus,
    /// which is your game, because the deck never takes focus.</summary>
    public static class InputSender
    {
        // Keys that need the "extended" flag when sent as scan codes.
        static readonly HashSet<int> ExtendedVks = new()
        {
            0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, // PgUp PgDn End Home arrows
            0x2C, 0x2D, 0x2E, // PrintScreen Insert Delete
            0x5B, 0x5C, 0x5D, // LWin RWin Apps
            0x6F, 0x90, // Numpad divide, NumLock
            0xA3, 0xA5, // RCtrl RAlt
        };

        static INPUT KeyInput(int vk, bool up)
        {
            uint scanEx = MapVirtualKeyW((uint)vk, MAPVK_VK_TO_VSC_EX);
            ushort scan = (ushort)(scanEx & 0xFF);
            bool extended = ExtendedVks.Contains(vk) || (scanEx & 0xFF00) == 0xE000;
            // Media / volume / browser keys (0xA6-0xB7) have no normal scan code: send them as virtual keys.
            bool useScan = scan != 0 && !(vk >= 0xA6 && vk <= 0xB7);

            var ki = new KEYBDINPUT
            {
                wVk = useScan ? (ushort)0 : (ushort)vk,
                wScan = useScan ? scan : (ushort)0,
                dwFlags = (useScan ? KEYEVENTF_SCANCODE : 0) | (extended ? KEYEVENTF_EXTENDEDKEY : 0) | (up ? KEYEVENTF_KEYUP : 0),
            };
            return new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = ki } };
        }

        static void Send(params INPUT[] inputs)
        {
            if (inputs.Length == 0) return;
            SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        }

        /// <summary>Press and release a hotkey. Keys are held ~40 ms because many games only read
        /// the keyboard once per frame and miss instant taps. Runs off the UI thread.</summary>
        public static Task SendHotkeyAsync(Hotkey hk, int holdMs = 40) => Task.Run(() =>
        {
            var mods = new List<int>();
            if (hk.Ctrl) mods.Add(0xA2);   // VK_LCONTROL
            if (hk.Shift) mods.Add(0xA0);  // VK_LSHIFT
            if (hk.Alt) mods.Add(0xA4);    // VK_LMENU
            if (hk.Win) mods.Add(0x5B);    // VK_LWIN
            int main = hk.Key != Key.None ? KeyInterop.VirtualKeyFromKey(hk.Key) : 0;

            foreach (var m in mods) { Send(KeyInput(m, false)); Thread.Sleep(5); }
            if (main != 0) Send(KeyInput(main, false));
            Thread.Sleep(holdMs);
            if (main != 0) Send(KeyInput(main, true));
            foreach (var m in Enumerable.Reverse(mods)) { Thread.Sleep(5); Send(KeyInput(m, true)); }
        });

        public static void SendVirtualKey(int vk) => Send(KeyInput(vk, false), KeyInput(vk, true));

        public static Task TypeTextAsync(string text) => Task.Run(() =>
        {
            foreach (var ch in text)
            {
                if (ch == '\r') continue;
                if (ch == '\n') { Send(KeyInput(0x0D, false), KeyInput(0x0D, true)); continue; }
                var down = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } };
                var up = new INPUT { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } };
                Send(down, up);
                Thread.Sleep(2);
            }
        });

        public static void SendMedia(MediaCommand cmd)
        {
            int vk = cmd switch
            {
                MediaCommand.PlayPause => 0xB3,
                MediaCommand.Next => 0xB0,
                MediaCommand.Previous => 0xB1,
                MediaCommand.Stop => 0xB2,
                MediaCommand.VolumeUp => 0xAF,
                MediaCommand.VolumeDown => 0xAE,
                MediaCommand.Mute => 0xAD,
                _ => 0,
            };
            if (vk != 0) SendVirtualKey(vk);
        }
    }
}
