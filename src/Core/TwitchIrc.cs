using System;
using System.Collections.Generic;

namespace TouchDeck.Core
{
    /// <summary>A chat message (or moderation event) parsed from Twitch's IRC interface.</summary>
    public sealed record ChatLine(string Kind, string Id, string User, string Display, string Color, string Text);

    /// <summary>Parses the IRC lines Twitch chat sends (with the twitch.tv/tags capability).</summary>
    public static class TwitchIrc
    {
        /// <summary>Returns a ChatLine for PRIVMSG ("msg"), CLEARMSG ("delete", Id = message id) and CLEARCHAT
        /// ("clear", User = login or "" for the whole chat); null for anything else.</summary>
        public static ChatLine? Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            var tags = new Dictionary<string, string>(StringComparer.Ordinal);
            int i = 0;
            if (line[0] == '@')
            {
                int sp = line.IndexOf(' ');
                if (sp < 0) return null;
                foreach (var kv in line[1..sp].Split(';'))
                {
                    int eq = kv.IndexOf('=');
                    if (eq > 0) tags[kv[..eq]] = Unescape(kv[(eq + 1)..]);
                }
                i = sp + 1;
            }
            string prefix = "";
            if (i < line.Length && line[i] == ':')
            {
                int sp = line.IndexOf(' ', i);
                if (sp < 0) return null;
                prefix = line[(i + 1)..sp];
                i = sp + 1;
            }
            int cmdEnd = line.IndexOf(' ', i);
            string cmd = cmdEnd < 0 ? line[i..] : line[i..cmdEnd];
            string rest = cmdEnd < 0 ? "" : line[(cmdEnd + 1)..];
            int colon = rest.IndexOf(" :", StringComparison.Ordinal);
            string trailing = colon >= 0 ? rest[(colon + 2)..] : "";
            string login = prefix.Contains('!') ? prefix[..prefix.IndexOf('!')] : "";
            tags.TryGetValue("id", out var id);
            tags.TryGetValue("display-name", out var display);
            tags.TryGetValue("color", out var color);

            switch (cmd)
            {
                case "PRIVMSG":
                    // /me messages arrive wrapped in \u0001ACTION ... \u0001
                    if (trailing.StartsWith("\u0001ACTION ") && trailing.EndsWith("\u0001")) trailing = trailing[8..^1];
                    return new ChatLine("msg", id ?? "", login, string.IsNullOrEmpty(display) ? login : display!, color ?? "", trailing);
                case "CLEARMSG":
                    tags.TryGetValue("target-msg-id", out var target);
                    return new ChatLine("delete", target ?? "", "", "", "", "");
                case "CLEARCHAT":
                    return new ChatLine("clear", "", trailing, "", "", "");
                default:
                    return null;
            }
        }

        static string Unescape(string v) => v.Replace("\\s", " ").Replace("\\:", ";").Replace("\\r", "\r").Replace("\\n", "\n").Replace("\\\\", "\\");
    }
}
