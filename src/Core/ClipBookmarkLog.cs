using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace TouchDeck.Core
{
    public sealed record ClipBookmarkEntry(DateTimeOffset PressedAt, string? StreamTimecode,
        string? RecordingTimecode, string? Scene, string? Screenshot);

    public static class ClipBookmarkLog
    {
        static readonly SemaphoreSlim WriteLock = new(1, 1);

        // Inactive or unavailable OBS outputs never get a fabricated zero timestamp.
        public static string? ActiveTimecode(JsonNode? status) =>
            status?["outputActive"]?.GetValue<bool>() == true
                ? status["outputTimecode"]?.GetValue<string>() : null;

        public static async Task AppendAsync(string folder, ClipBookmarkEntry entry)
        {
            await WriteLock.WaitAsync().ConfigureAwait(false);
            try
            {
                Directory.CreateDirectory(folder);
                await File.AppendAllTextAsync(Path.Combine(folder, "bookmarks.jsonl"),
                    JsonSerializer.Serialize(entry) + Environment.NewLine).ConfigureAwait(false);
            }
            finally { WriteLock.Release(); }
        }
    }
}
